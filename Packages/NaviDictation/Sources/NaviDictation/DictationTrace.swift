import Foundation

struct DictationTrace: Codable, Sendable, Equatable {
    var schemaVersion: Int
    var captureID: UUID
    var historyItemID: UUID?
    var capturedAt: String
    var platform: Platform
    var appVersion: String
    var build: String
    var osVersion: String
    var sourceApp: SourceApp
    var engine: String
    var modelVersion: String?
    var locale: String?
    var audio: Audio
    var formatting: Formatting
    var vocabulary: [Vocabulary]
    var timing: Timing
    var passes: [Pass]
    var segments: [Segment]
    var reusedPassID: Int?
    var rawASR: String?
    var postVocabSeam: String
    var postRules: String
    var postModel: String
    var finalOutput: String
    var flagged: Bool
    var flagNote: String?

    private enum CodingKeys: String, CodingKey {
        case schemaVersion = "schema_version"
        case captureID = "capture_id"
        case historyItemID = "history_item_id"
        case capturedAt = "captured_at"
        case platform
        case appVersion = "app_version"
        case build
        case osVersion = "os_version"
        case sourceApp = "source_app"
        case engine
        case modelVersion = "model_version"
        case locale
        case audio
        case formatting
        case vocabulary
        case timing
        case passes
        case segments
        case reusedPassID = "reused_pass_id"
        case rawASR = "raw_asr"
        case postVocabSeam = "post_vocab_seam"
        case postRules = "post_rules"
        case postModel = "post_model"
        case finalOutput = "final_output"
        case flagged
        case flagNote = "flag_note"
    }

    func encode(to encoder: any Encoder) throws {
        var values = encoder.container(keyedBy: CodingKeys.self)
        try values.encode(schemaVersion, forKey: .schemaVersion)
        try values.encode(captureID.uuidString.lowercased(), forKey: .captureID)
        try values.encode(historyItemID?.uuidString.lowercased(), forKey: .historyItemID)
        try values.encode(capturedAt, forKey: .capturedAt)
        try values.encode(platform, forKey: .platform)
        try values.encode(appVersion, forKey: .appVersion)
        try values.encode(build, forKey: .build)
        try values.encode(osVersion, forKey: .osVersion)
        try values.encode(sourceApp, forKey: .sourceApp)
        try values.encode(engine, forKey: .engine)
        try values.encode(modelVersion, forKey: .modelVersion)
        try values.encode(locale, forKey: .locale)
        try values.encode(audio, forKey: .audio)
        try values.encode(formatting, forKey: .formatting)
        try values.encode(vocabulary, forKey: .vocabulary)
        try values.encode(timing, forKey: .timing)
        try values.encode(passes, forKey: .passes)
        try values.encode(segments, forKey: .segments)
        try values.encode(reusedPassID, forKey: .reusedPassID)
        try values.encode(rawASR, forKey: .rawASR)
        try values.encode(postVocabSeam, forKey: .postVocabSeam)
        try values.encode(postRules, forKey: .postRules)
        try values.encode(postModel, forKey: .postModel)
        try values.encode(finalOutput, forKey: .finalOutput)
        try values.encode(flagged, forKey: .flagged)
        try values.encode(flagNote, forKey: .flagNote)
    }
}

extension DictationTrace {
    struct SourceApp: Codable, Sendable, Equatable {
        let name: String?
        let bundleID: String?

        private enum CodingKeys: String, CodingKey {
            case name
            case bundleID = "bundle_id"
        }

        func encode(to encoder: any Encoder) throws {
            var values = encoder.container(keyedBy: CodingKeys.self)
            try values.encode(name, forKey: .name)
            try values.encode(bundleID, forKey: .bundleID)
        }
    }

    struct Audio: Codable, Sendable, Equatable {
        let sampleRateHz: Int
        let channels: Int
        let sampleCount: Int

        private enum CodingKeys: String, CodingKey {
            case sampleRateHz = "sample_rate_hz"
            case channels
            case sampleCount = "sample_count"
        }
    }

    struct Formatting: Codable, Sendable, Equatable {
        let numbers: Bool
        let lists: Bool
        let punctuation: Bool
        let protectedTerms: [String]

        private enum CodingKeys: String, CodingKey {
            case numbers
            case lists
            case punctuation
            case protectedTerms = "protected_terms"
        }
    }

    struct Vocabulary: Codable, Sendable, Equatable {
        let id: Int
        let terms: [Term]

        private enum CodingKeys: String, CodingKey {
            case id
            case terms
        }
    }

    struct Term: Codable, Sendable, Equatable {
        let text: String
        let soundsLike: [String]
        let learned: Bool

        private enum CodingKeys: String, CodingKey {
            case text
            case soundsLike = "sounds_like"
            case learned
        }
    }

    struct Timing: Codable, Sendable, Equatable {
        let releaseMs: Double
        let tailEndMs: Double?
        let heardMs: Double?
        let textReadyMs: Double
        let releaseToTextMs: Double
        let queueDurationMs: Double?

        private enum CodingKeys: String, CodingKey {
            case releaseMs = "release_ms"
            case tailEndMs = "tail_end_ms"
            case heardMs = "heard_ms"
            case textReadyMs = "text_ready_ms"
            case releaseToTextMs = "release_to_text_ms"
            case queueDurationMs = "queue_duration_ms"
        }

        func encode(to encoder: any Encoder) throws {
            var values = encoder.container(keyedBy: CodingKeys.self)
            try values.encode(releaseMs, forKey: .releaseMs)
            try values.encode(tailEndMs, forKey: .tailEndMs)
            try values.encode(heardMs, forKey: .heardMs)
            try values.encode(textReadyMs, forKey: .textReadyMs)
            try values.encode(releaseToTextMs, forKey: .releaseToTextMs)
            try values.encode(queueDurationMs, forKey: .queueDurationMs)
        }
    }

    struct Pass: Codable, Sendable, Equatable {
        let id: Int
        let trigger: Trigger
        let startSample: Int
        let endSample: Int
        let startedMs: Double
        let durationMs: Double
        let status: Status
        let cutAfterSample: Int?
        let committedCount: Int
        let vocabularyID: Int?
        let vocabularyResult: VocabularyResult
        let rawASR: String?
        let postVocab: String?
        let postVocabSeam: [String]
        let tokens: [Token]

        private enum CodingKeys: String, CodingKey {
            case id
            case trigger
            case startSample = "start_sample"
            case endSample = "end_sample"
            case startedMs = "started_ms"
            case durationMs = "duration_ms"
            case status
            case cutAfterSample = "cut_after_sample"
            case committedCount = "committed_count"
            case vocabularyID = "vocabulary_id"
            case vocabularyResult = "vocabulary_result"
            case rawASR = "raw_asr"
            case postVocab = "post_vocab"
            case postVocabSeam = "post_vocab_seam"
            case tokens
        }

        func encode(to encoder: any Encoder) throws {
            var values = encoder.container(keyedBy: CodingKeys.self)
            try values.encode(id, forKey: .id)
            try values.encode(trigger, forKey: .trigger)
            try values.encode(startSample, forKey: .startSample)
            try values.encode(endSample, forKey: .endSample)
            try values.encode(startedMs, forKey: .startedMs)
            try values.encode(durationMs, forKey: .durationMs)
            try values.encode(status, forKey: .status)
            try values.encode(cutAfterSample, forKey: .cutAfterSample)
            try values.encode(committedCount, forKey: .committedCount)
            try values.encode(vocabularyID, forKey: .vocabularyID)
            try values.encode(vocabularyResult, forKey: .vocabularyResult)
            try values.encode(rawASR, forKey: .rawASR)
            try values.encode(postVocab, forKey: .postVocab)
            try values.encode(postVocabSeam, forKey: .postVocabSeam)
            try values.encode(tokens, forKey: .tokens)
        }
    }

    struct Token: Codable, Sendable, Equatable {
        let text: String
        let startSample: Int
        let endSample: Int

        private enum CodingKeys: String, CodingKey {
            case text
            case startSample = "start_sample"
            case endSample = "end_sample"
        }
    }

    struct Segment: Codable, Sendable, Equatable {
        let passID: Int
        let sentenceIndex: Int
        let selectedBy: Selection
        let postVocabSeam: String
        let postRules: String
        let modelCandidate: String?
        let modelDecision: ModelDecision
        let unsaidWords: [String]
        let postModel: String
        let cleanupDurationMs: Double?

        private enum CodingKeys: String, CodingKey {
            case passID = "pass_id"
            case sentenceIndex = "sentence_index"
            case selectedBy = "selected_by"
            case postVocabSeam = "post_vocab_seam"
            case postRules = "post_rules"
            case modelCandidate = "model_candidate"
            case modelDecision = "model_decision"
            case unsaidWords = "unsaid_words"
            case postModel = "post_model"
            case cleanupDurationMs = "cleanup_duration_ms"
        }

        func encode(to encoder: any Encoder) throws {
            var values = encoder.container(keyedBy: CodingKeys.self)
            try values.encode(passID, forKey: .passID)
            try values.encode(sentenceIndex, forKey: .sentenceIndex)
            try values.encode(selectedBy, forKey: .selectedBy)
            try values.encode(postVocabSeam, forKey: .postVocabSeam)
            try values.encode(postRules, forKey: .postRules)
            try values.encode(modelCandidate, forKey: .modelCandidate)
            try values.encode(modelDecision, forKey: .modelDecision)
            try values.encode(unsaidWords, forKey: .unsaidWords)
            try values.encode(postModel, forKey: .postModel)
            try values.encode(cleanupDurationMs, forKey: .cleanupDurationMs)
        }
    }

    enum Platform: String, Codable, Sendable {
        case macos
        case windows
        case ios
    }

    enum Trigger: String, Codable, Sendable {
        case timer
        case quiet
        case tail
        case whole
    }

    enum Status: String, Codable, Sendable {
        case applied
        case stale
        case failed
    }

    enum VocabularyResult: String, Codable, Sendable {
        case applied
        case unchanged
        case skipped
        case error
    }

    enum Selection: String, Codable, Sendable {
        case committed
        case reused
        case tail
        case whole
    }

    enum ModelDecision: String, Codable, Sendable {
        case emptyInput = "empty_input"
        case rulesOnly = "rules_only"
        case unavailable
        case timeout
        case error
        case emptyCandidate = "empty_candidate"
        case lengthRatio = "length_ratio"
        case unsaidWords = "unsaid_words"
        case accepted
        case unsupported
    }

}

extension DictationTrace {
    static func timestamp(_ date: Date) -> String {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return formatter.string(from: date)
    }

    static func date(_ timestamp: String) -> Date? {
        guard timestamp.hasSuffix("Z") || timestamp.hasSuffix("+00:00") else { return nil }
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let date = formatter.date(from: timestamp) { return date }
        formatter.formatOptions = [.withInternetDateTime]
        return formatter.date(from: timestamp)
    }

    enum Invalid: Error { case bundle }

    static func decode(_ data: Data) throws -> Self {
        guard String(data: data, encoding: .utf8) != nil,
              let root = try JSONSerialization.jsonObject(with: data) as? [String: Any],
              let source = root["source_app"] as? [String: Any],
              let timing = root["timing"] as? [String: Any],
              let passes = root["passes"] as? [[String: Any]],
              let segments = root["segments"] as? [[String: Any]],
              has(["history_item_id", "model_version", "locale", "reused_pass_id", "raw_asr", "flag_note"], in: root),
              has(["name", "bundle_id"], in: source),
              has(["tail_end_ms", "heard_ms", "queue_duration_ms"], in: timing),
              passes.allSatisfy({ has(["cut_after_sample", "vocabulary_id", "raw_asr", "post_vocab"], in: $0) }),
              segments.allSatisfy({ has(["model_candidate", "cleanup_duration_ms"], in: $0) }),
              let id = root["capture_id"] as? String, id == id.lowercased()
        else { throw Invalid.bundle }
        if let historyID = root["history_item_id"] as? String, historyID != historyID.lowercased() {
            throw Invalid.bundle
        }
        let trace = try JSONDecoder().decode(Self.self, from: data)
        try trace.validate()
        return trace
    }

    private static func has(_ keys: [String], in object: [String: Any]) -> Bool {
        keys.allSatisfy { object[$0] != nil }
    }

    func validate() throws {
        guard schemaVersion == 1, Self.date(capturedAt) != nil,
              audio.sampleRateHz == 16_000, audio.channels == 1, audio.sampleCount > 0,
              passes.count <= 512, !passes.isEmpty, !segments.isEmpty, !finalOutput.isEmpty,
              (flagNote?.unicodeScalars.count ?? 0) <= 500, flagged || flagNote == nil,
              timing.releaseMs >= 0, timing.textReadyMs >= timing.releaseMs,
              abs(timing.releaseToTextMs - (timing.textReadyMs - timing.releaseMs)) < 0.001,
              [timing.tailEndMs, timing.heardMs, timing.queueDurationMs].compactMap({ $0 })
                .allSatisfy({ $0.isFinite && $0 >= 0 })
        else { throw Invalid.bundle }
        let vocabularyIDs = Set(vocabulary.map(\.id))
        guard vocabularyIDs.count == vocabulary.count, vocabularyIDs.allSatisfy({ $0 >= 0 }) else {
            throw Invalid.bundle
        }
        for (index, pass) in passes.enumerated() {
            guard pass.id == index, pass.startSample >= 0, pass.endSample > pass.startSample,
                  pass.endSample <= audio.sampleCount, pass.startedMs >= 0, pass.durationMs >= 0,
                  (0...pass.postVocabSeam.count).contains(pass.committedCount),
                  (pass.cutAfterSample == nil) == (pass.committedCount == 0),
                  pass.cutAfterSample.map({ $0 > pass.startSample && $0 < pass.endSample }) ?? true,
                  pass.vocabularyID.map(vocabularyIDs.contains) ?? true,
                  pass.tokens.allSatisfy({
                      $0.startSample >= pass.startSample && $0.endSample <= pass.endSample
                          && $0.startSample <= $0.endSample
                  })
            else { throw Invalid.bundle }
            if pass.status == .failed {
                guard pass.rawASR == nil, pass.postVocab == nil, pass.postVocabSeam.isEmpty,
                      pass.tokens.isEmpty else { throw Invalid.bundle }
            }
        }
        if let reusedPassID {
            guard passes.indices.contains(reusedPassID), passes[reusedPassID].status == .applied,
                  [.timer, .quiet].contains(passes[reusedPassID].trigger)
            else { throw Invalid.bundle }
        }
        for segment in segments {
            guard passes.indices.contains(segment.passID) else { throw Invalid.bundle }
            let pass = passes[segment.passID]
            guard pass.status == .applied, pass.postVocabSeam.indices.contains(segment.sentenceIndex),
                  pass.postVocabSeam[segment.sentenceIndex] == segment.postVocabSeam,
                  segment.modelDecision == .accepted || segment.postModel == segment.postRules,
                  segment.cleanupDurationMs.map({ $0.isFinite && $0 >= 0 }) ?? true
            else { throw Invalid.bundle }
            switch segment.selectedBy {
            case .committed:
                guard segment.sentenceIndex < pass.committedCount else { throw Invalid.bundle }
            case .reused:
                guard pass.id == reusedPassID, segment.sentenceIndex >= pass.committedCount
                else { throw Invalid.bundle }
            case .tail:
                guard pass.trigger == .tail else { throw Invalid.bundle }
            case .whole:
                guard pass.trigger == .whole else { throw Invalid.bundle }
            }
        }
    }

    func replacingWholeRange(_ sampleCount: Int) -> Self {
        var trace = self
        trace.audio = Audio(sampleRateHz: 16_000, channels: 1, sampleCount: sampleCount)
        trace.passes = passes.map { pass in
            guard pass.trigger == .whole else { return pass }
            return Pass(
                id: pass.id, trigger: .whole, startSample: 0, endSample: sampleCount,
                startedMs: pass.startedMs, durationMs: pass.durationMs, status: pass.status,
                cutAfterSample: nil, committedCount: 0, vocabularyID: pass.vocabularyID,
                vocabularyResult: pass.vocabularyResult, rawASR: pass.rawASR, postVocab: pass.postVocab,
                postVocabSeam: pass.postVocabSeam, tokens: pass.tokens
            )
        }
        return trace
    }
}

struct TraceRecognition: Sendable {
    let raw: String
    let text: String
    let tokens: [Sentences.Token]
    let terms: [BoostTerm]?
    let result: DictationTrace.VocabularyResult
}
