// Adapted from Hex, ios/HEXMobileTests/TranscriptCleanupTests.swift
// https://github.com/anomalyco/hex at 741c789db982 (2026-12-07)
//
// MIT License. Copyright (c) 2026 Christopher Langton.
// Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
// associated documentation files (the "Software"), to deal in the Software without restriction,
// including without limitation the rights to use, copy, modify, merge, publish, distribute,
// sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions: The above copyright notice and this
// permission notice shall be included in all copies or substantial portions of the Software.
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED.

import Foundation
import Testing
@testable import NaviDictation

func XCTAssertEqual<T: Equatable>(
    _ actual: T, _ expected: T, _ message: String = "", sourceLocation: SourceLocation = #_sourceLocation
) {
    #expect(actual == expected, Comment(rawValue: message), sourceLocation: sourceLocation)
}

@Suite struct SpokenSymbolsTests {
    @Test func testSpokenAtSignsBecomeAddresses() {
        for (spoken, written) in [
            ("john at the rate gmail dot com", "john@gmail.com"),
            ("Mail it to John at the rate Gmail dot com.", "Mail it to john@gmail.com."),
            ("My email is priya dot sharma at the rate company dot co dot in, call me too",
             "My email is priya.sharma@company.co.in, call me too"),
            ("Write to support at the rate hex.app today", "Write to support@hex.app today"),
            ("rahul123 at sign yahoo dot com", "rahul123@yahoo.com"),
            ("At the rate gmail dot com addresses work", "@gmail.com addresses work"),
            ("Type the at sign, then your name", "Type the @, then your name"),
            ("Press at sign.", "Press @."),
            ("ravi at the rate, gmail dot com", "ravi@gmail.com"),
            ("My email is John at the rategmail.com.", "My email is john@gmail.com."),
            ("Send it to Priya at signyahoo.com.", "Send it to priya@yahoo.com."),
            ("My email is John at the rate gmail.com", "My email is john@gmail.com"),
        ] {
            XCTAssertEqual(SpokenSymbols.symbols(in: spoken), written, spoken)
        }
    }

    @Test func testAtInItsOwnMeaningStays() {
        for spoken in [
            "Prices are growing at the rate of 5% a year.",
            "At the rate of knots, we'll be there soon.",
            "We are spending at the rate we planned.",
            "At the rate you're going, you'll finish early.",
            "Meet me at the office at 5.",
            "Look at that dot on the map.",
            "I'm good at sign language.",
            "john at the rate gmail",
            "Send it at the rate",
            "Wait at the gate dot com",
            "Send it to priya@yahoo.com",
            "My email is john at gmail.com.",
            "Prices Are growing at the rate of5% a year",
            "Rates went up at the ratepayers' meeting.",
        ] {
            XCTAssertEqual(SpokenSymbols.symbols(in: spoken), spoken)
        }
    }

    @Test func testSpokenCountsBecomeDigits() {
        for (heard, written) in [
            ("Test one, 2, 3.", "Test 1, 2, 3."),
            ("Test one, two, three.", "Test 1, 2, 3."),
            ("Test, one, two, three.", "Test, 1, 2, 3."),
            ("Testing one two three.", "Testing 1, 2, 3."),
            ("Testing, testing, one, 2, 3.", "Testing, testing, 1, 2, 3."),
            ("One, two, three, testing.", "1, 2, 3, testing."),
            ("Counting one, two, three, four.", "Counting 1, 2, 3, 4."),
            ("One, two, three, go!", "1, 2, 3, go!"),
            ("Test 1, 2, 3", "Test 1, 2, 3"),
            ("Test 123", "Test 1, 2, 3"),
            ("Testing 123.", "Testing 1, 2, 3."),
            ("Testing testing 123", "Testing testing 1, 2, 3"),
            ("Test, 123", "Test, 1, 2, 3"),
            ("Testing 1234, can you hear me?", "Testing 1, 2, 3, 4, can you hear me?"),
        ] {
            XCTAssertEqual(SpokenSymbols.counts(in: heard), written, heard)
        }
    }

    @Test func testOtherNumbersStayAsSaid() {
        for heard in [
            "I have two dogs and three cats.",
            "Chapter one, two and three are done.",
            "We'll meet at 1, 2, or 3.",
            "One, two, buckle my shoe. Three, four, shut the door.",
            "Two, three, four, five.",
            "Test one, two.",
            "Zero, one, two, three.",
            "Twenty one two three.",
            "One. Two. Three.",
            "Test. 1. 2. 3.",
            "Room 123 is free.",
            "Test 123 passed.",
            "This is a test. 123 people came.",
            "Test 132.",
            "Counting 1234",
            "Call 1-2-3 now.",
        ] {
            XCTAssertEqual(SpokenSymbols.counts(in: heard), heard)
        }
    }
}

@Suite struct SpokenNumbersTests {
    private struct Fixture: Decodable {
        struct Case: Decodable {
            let said: String
            let written: String
            let terms: [String]?
        }

        let numbers: [Case]
        let withLists: [Case]
    }

    private func fixture() throws -> Fixture {
        var folder = URL(filePath: #filePath)
        for _ in 0..<5 { folder.deleteLastPathComponent() }
        let file = folder.appending(path: "shared-fixtures/dictation/numbers.json")
        return try JSONDecoder().decode(Fixture.self, from: Data(contentsOf: file))
    }

    @Test func sharedCasesMatchWindows() throws {
        let cases = try fixture().numbers
        #expect(cases.count > 200)
        for item in cases {
            let written = SpokenNumbers.digits(in: item.said, protectedTerms: item.terms ?? [])
            XCTAssertEqual(written, item.written, item.said)
            XCTAssertEqual(SpokenNumbers.digits(in: written, protectedTerms: item.terms ?? []), written, "twice: " + item.said)
        }
    }

    @Test func digitsAndListsWorkTogether() throws {
        for item in try fixture().withLists {
            XCTAssertEqual(DictationFormatter.format(item.said, with: .all), item.written, item.said)
        }
    }

    @Test func everyShortRunOfNumberWordsIsSafe() {
        let words = [
            "one", "two", "ten", "twenty", "hundred", "million", "and", "point", "oh", "to", "percent", "dogs", "5", "at",
        ]
        for first in words {
            for second in words {
                for third in words {
                    let text = "\(first) \(second) \(third)"
                    #expect(!SpokenNumbers.digits(in: text).isEmpty)
                }
            }
        }
    }
}
