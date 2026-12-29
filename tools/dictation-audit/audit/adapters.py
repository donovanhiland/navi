"""Stateless text/audio adapters. The CLI owns the consent gate."""

import base64
from http.client import HTTPException
import json
from urllib import error, request

from .bundle import AuditError, decode_json, require
from .pipeline import AUDIO_PROMPT, DIAGNOSIS_PROMPT, POLISH_PROMPT, SCORES

PROVIDERS = ("fake", "openai", "gemini")
MAX_RESPONSE = 2 * 1024 * 1024


class FakeAdapter:
    """Deterministic placeholders for testing or an offline dry run."""

    model_id = "fake-v1"

    def transcribe(self, wav, locale):
        return json.dumps({"verbatim_ref": "Um, this is synthetic audit output.", "uncertain_spans": []})

    def polish(self, verbatim_ref):
        return json.dumps({"ideal_polished": "This is synthetic audit output."})

    def diagnose(self, verbatim_ref, uncertain_spans, ideal_polished, evidence):
        return json.dumps({
            "scores": {name: 2 for name in SCORES}, "meaning_drift": False,
            "review_status": "needs_review", "findings": [],
        })


class NoRedirect(request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class RemoteAdapter:
    def __init__(self, model_id, key):
        self.model_id = model_id
        self._key = key
        # Use fixed provider hosts and prevent a redirect from forwarding credentials.
        self._opener = request.build_opener(request.ProxyHandler({}), NoRedirect())

    def transcribe(self, wav, locale):
        return self.complete(AUDIO_PROMPT, {"locale": locale}, wav)

    def polish(self, verbatim_ref):
        return self.complete(POLISH_PROMPT, {"verbatim_ref": verbatim_ref})

    def diagnose(self, verbatim_ref, uncertain_spans, ideal_polished, evidence):
        return self.complete(DIAGNOSIS_PROMPT, {
            "verbatim_ref": verbatim_ref, "uncertain_spans": uncertain_spans,
            "ideal_polished": ideal_polished, "trace_evidence": evidence,
        })

    def post(self, url, headers, body):
        try:
            req = request.Request(url, json.dumps(body).encode("ascii"), {
                "Content-Type": "application/json", **headers,
            })
            with self._opener.open(req, timeout=120) as response:
                content = response.read(MAX_RESPONSE + 1)
        except error.HTTPError as exc:
            exc.close()
            raise AuditError(f"provider rejected the request (HTTP {exc.code})") from None
        except (OSError, ValueError, HTTPException):
            raise AuditError("provider request failed") from None
        require(len(content) <= MAX_RESPONSE, "provider response", "response exceeds size limit")
        return decode_json(content.decode("utf-8", errors="strict"), "provider response")


class OpenAIAdapter(RemoteAdapter):
    def complete(self, instructions, data, wav=None):
        parts = [{"type": "text", "text": json.dumps(data)}]
        if wav is not None:
            parts.append({"type": "input_audio", "input_audio": {
                "format": "wav", "data": base64.b64encode(wav).decode("ascii"),
            }})
        payload = {
            "model": self.model_id, "store": False,
            "messages": [
                {"role": "system", "content": instructions},
                {"role": "user", "content": parts},
            ],
        }
        if wav is not None:
            payload["modalities"] = ["text"]
        else:
            payload["response_format"] = {"type": "json_object"}
        response = self.post("https://api.openai.com/v1/chat/completions",
                             {"Authorization": f"Bearer {self._key}"}, payload)
        try:
            choice = response["choices"][0]
            message = choice["message"]
            require(choice["finish_reason"] == "stop" and not message.get("refusal"),
                    "OpenAI response", "incomplete or refused")
            return message["content"]
        except (KeyError, TypeError, IndexError, AttributeError):
            raise AuditError("invalid OpenAI response envelope") from None


class GeminiAdapter(RemoteAdapter):
    def complete(self, instructions, data, wav=None):
        parts = [{"text": json.dumps(data)}]
        if wav is not None:
            parts.append({"inlineData": {
                "mimeType": "audio/wav", "data": base64.b64encode(wav).decode("ascii"),
            }})
        response = self.post(
            f"https://generativelanguage.googleapis.com/v1beta/models/{self.model_id}:generateContent",
            {"x-goog-api-key": self._key},
            {"systemInstruction": {"parts": [{"text": instructions}]},
             "contents": [{"role": "user", "parts": parts}],
             "generationConfig": {"responseMimeType": "application/json"}},
        )
        try:
            candidate = response["candidates"][0]
            require(candidate["finishReason"] == "STOP", "Gemini response", "incomplete or refused")
            return "".join(part["text"] for part in candidate["content"]["parts"]
                           if "text" in part and not part.get("thought"))
        except (KeyError, TypeError, IndexError, AttributeError):
            raise AuditError("invalid Gemini response envelope") from None
