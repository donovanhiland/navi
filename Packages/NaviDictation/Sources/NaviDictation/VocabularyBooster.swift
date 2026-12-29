import FluidAudio
import Foundation

struct VocabularyBooster: Sendable {
    struct Result: Sendable {
        let text: String
        let applied: [VocabularySwap]
        let rejected: [VocabularySwap]
        var skipped = false
    }

    static let candidateSimilarity: Float = 0.55
    static let bias: Float = 4.5
    static let marginSeconds = 0.5
    static let config = VocabularyRescorer.Config(shortTermCbwTaperPivot: 5, spotterRescueEnabled: false)

    let termCount: Int
    let terms: [BoostTerm]
    private let context: CustomVocabularyContext
    private let learned: Set<String>
    private let spotter: CtcKeywordSpotter
    private let rescorer: VocabularyRescorer

    init(terms: [BoostTerm], models: CtcModels) async throws {
        let directory = CtcModels.defaultCacheDirectory(for: models.variant)
        let tokenizer = try await CtcTokenizer.load(from: directory)
        var installed: [BoostTerm] = []
        let tokenized = terms.compactMap { term -> CustomVocabularyTerm? in
            let tokens = tokenizer.encode(term.text)
            guard !tokens.isEmpty else { return nil }
            installed.append(term)
            return CustomVocabularyTerm(
                text: term.text, aliases: term.soundsLike.isEmpty ? nil : term.soundsLike, ctcTokenIds: tokens
            )
        }
        context = CustomVocabularyContext(terms: tokenized)
        termCount = tokenized.count
        self.terms = installed
        learned = Set(terms.filter(\.isLearned).map(\.text))
        spotter = CtcKeywordSpotter(models: models, blankId: models.vocabulary.count)
        rescorer = try await VocabularyRescorer.create(
            spotter: spotter, vocabulary: context, config: Self.config, ctcModelDirectory: directory
        )
    }

    func boost(_ text: String, timings: [TokenTiming], samples: [Float]) async throws -> Result {
        let untouched = Result(text: text, applied: [], rejected: [])
        let skipped = Result(text: text, applied: [], rejected: [], skipped: true)
        guard rescorer.hasCTCRescoringCandidates(
            transcript: text, tokenTimings: timings, minSimilarity: Self.candidateSimilarity
        ) else { return skipped }
        let spotted = try await spotter.spotKeywordsWithLogProbs(audioSamples: samples, customVocabulary: context)
        guard !spotted.logProbs.isEmpty else { return untouched }
        let evidence = rescorer.ctcTokenEvaluateCandidates(
            transcript: text, tokenTimings: timings, logProbs: spotted.logProbs, frameDuration: spotted.frameDuration,
            cbw: Self.bias, marginSeconds: Self.marginSeconds, minSimilarity: Self.candidateSimilarity
        )
        let winners = evidence.candidates.filter { $0.legacyOutcome == .applied }.compactMap(swap)
        let runnersUp = evidence.candidates.filter { $0.legacyOutcome == .supersededByOverlap }.compactMap(swap)
        guard !winners.isEmpty else { return untouched }
        let known = await Self.knownWords(among: VocabularyJudge.heardWords(in: winners + runnersUp))
        let applied = VocabularyJudge.chosen(from: winners, runnersUp: runnersUp, isKnownWord: known.contains)
        return Result(
            text: VocabularyJudge.applying(applied, to: text),
            applied: applied,
            rejected: winners.filter { !applied.contains($0) }
        )
    }

    private func swap(_ candidate: VocabularyRescorer.CandidateEvidence) -> VocabularySwap? {
        guard let range = candidate.baseTextUTF8Range,
              let termScore = candidate.rawVocabularyCTCScore,
              let heardScore = candidate.rawOriginalCTCScore
        else { return nil }
        return VocabularySwap(
            heard: candidate.basePhrase,
            term: candidate.canonicalTerm,
            isLearned: learned.contains(candidate.canonicalTerm),
            matchedSoundsLike: VocabularyJudge.saysExactly(candidate.basePhrase, candidate.matchedAlias),
            similarity: candidate.similarity,
            termScore: termScore,
            heardScore: heardScore,
            range: range
        )
    }

    @MainActor
    private static func knownWords(among words: Set<String>) -> Set<String> {
        words.filter { SystemDictionary.knows($0) }
    }
}
