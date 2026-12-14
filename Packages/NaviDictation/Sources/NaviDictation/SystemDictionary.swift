import Foundation
#if canImport(AppKit)
import AppKit
#else
import UIKit
#endif

@MainActor
public enum SystemDictionary {
    private static let english = "en_US"
    private static let languages: [String] = {
        let preferred = Locale.preferredLanguages.map { $0.replacingOccurrences(of: "-", with: "_") }
        let spoken = available.filter { language in
            preferred.contains { $0 == language || $0.prefix(2) == language }
        }
        return [english] + spoken.filter { $0 != english }
    }()
    private static var typos: [String: Bool] = [:]

    public static func knows(_ word: String) -> Bool {
        let lowered = word.lowercased()
        let capitalized = lowered.prefix(1).uppercased() + lowered.dropFirst()
        return languages.contains { isSpelledRight(lowered, in: $0) || isSpelledRight(capitalized, in: $0) }
    }

    public static func looksLikeTypo(_ word: String) -> Bool {
        if let answer = typos[word] { return answer }
        let answer = guesses(for: word).contains { WordLearner.isOneEditAway(word, $0) }
        typos[word] = answer
        return answer
    }

    #if canImport(AppKit)
    private static var available: [String] { NSSpellChecker.shared.availableLanguages }

    private static func isSpelledRight(_ word: String, in language: String) -> Bool {
        let range = NSSpellChecker.shared.checkSpelling(
            of: word, startingAt: 0, language: language, wrap: false, inSpellDocumentWithTag: 0, wordCount: nil
        )
        return range.location == NSNotFound
    }

    private static func guesses(for word: String) -> [String] {
        let range = NSRange(location: 0, length: word.utf16.count)
        return NSSpellChecker.shared.guesses(
            forWordRange: range, in: word, language: english, inSpellDocumentWithTag: 0
        ) ?? []
    }
    #else
    private static var available: [String] { UITextChecker.availableLanguages }

    private static func isSpelledRight(_ word: String, in language: String) -> Bool {
        let range = NSRange(location: 0, length: word.utf16.count)
        return UITextChecker().rangeOfMisspelledWord(
            in: word, range: range, startingAt: 0, wrap: false, language: language
        ).location == NSNotFound
    }

    private static func guesses(for word: String) -> [String] {
        let range = NSRange(location: 0, length: word.utf16.count)
        return UITextChecker().guesses(forWordRange: range, in: word, language: english) ?? []
    }
    #endif
}
