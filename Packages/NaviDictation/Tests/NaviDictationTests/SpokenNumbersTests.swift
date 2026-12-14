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
    @Test func testSpokenNumbersBecomeDigits() {
        for (heard, written) in [
            ("Between five and ten minutes.", "Between 5 and 10 minutes."),
            ("Two or three days.", "Two or three days."),
            ("One to two hours.", "1 to 2 hours."),
            ("Meet at seven fifteen pm.", "Meet at 7:15 pm."),
            ("Seven oh five am.", "7:05 am."),
            ("At five o'clock.", "At 5 o'clock."),
            ("It's one mile away.", "It's 1 mile away."),
            ("It costs one dollar.", "It costs $1."),
            ("Five million dollars.", "$5 million."),
            ("Two thousand and five.", "2005."),
            ("May second.", "May 2nd."),
            ("On the first of may.", "On the 1st of may."),
            ("On September thirtieth.", "On September 30th."),
            ("Five point five dollars.", "$5.50."),
            ("Call five five five, one two three, four five six seven.", "Call 555-123-4567."),
            ("Built in nineteen oh five.", "Built in 1905."),
            ("It's minus one.", "It's -1."),
            ("Twenty-five people.", "25 people."),
            ("Two hundred people.", "200 people."),
            ("Three point five million.", "3.5 million."),
            ("Twenty one guns.", "21 guns."),
            ("Six feet.", "6 feet."),
            ("A hundred and fifty people came.", "150 people came."),
            ("About a hundred and twenty.", "About 120."),
            ("It was a hundred and five degrees.", "It was 105 degrees."),
            ("I gave a hundred and ten percent.", "I gave 110%."),
            ("A thousand and one nights.", "1001 nights."),
            ("One point twenty one gigawatts.", "1.21 gigawatts."),
            ("Ten to fifteen percent.", "10 to 15%."),
            ("Five to ten percent.", "5 to 10%."),
            ("Fifty one percent.", "51%."),
            ("One in ten people.", "1 in 10 people."),
            ("Eight out of ten cats.", "8 out of 10 cats."),
            ("Nine times out of ten.", "9 times out of 10."),
            ("From zero to one hundred.", "From 0 to 100."),
            ("She is five foot six.", "She is 5 foot 6."),
            ("The code is oh four seven two.", "The code is 0472."),
            ("My zip is nine oh two one oh.", "My zip is 90210."),
            ("Area fifty one.", "Area 51."),
            ("Apollo thirteen.", "Apollo 13."),
            ("I shop at Forever Twenty One.", "I shop at Forever 21."),
            ("iPhone seventeen pro.", "iPhone 17 pro."),
            ("Windows eleven.", "Windows 11."),
            ("Twenty people came.", "20 people came."),
        ] {
            XCTAssertEqual(SpokenNumbers.digits(in: heard), written, heard)
        }
    }

    @Test func testSpokenNumbersLeaveTheRestAsSaid() {
        for heard in [
            "One of them is broken.",
            "No one came to the meeting.",
            "That's the one I wanted.",
            "For once, it worked.",
            "To be honest, I won the game.",
            "I want to go too.",
            "Give me a second.",
            "We'll go through them one by one.",
            "We need one more chair.",
            "Use half a cup of sugar.",
            "Two thirds of the team agreed.",
            "I'll be there in one and a half hours.",
            "She finished first in the race.",
            "This is the third time I've asked.",
            "Let's meet at three thirty.",
            "The app is four ninety nine a month.",
            "Lunch was twelve fifty.",
            "The score was three to one.",
            "Kids aged eight to twelve can join.",
            "I ate breakfast at eight.",
            "We shipped build one thirty this morning.",
            "I work nine to five.",
            "The five point plan.",
            "Back in the nineteen nineties.",
            "Just my two cents.",
            "Ten to five.",
            "One or two people came.",
            "We sold 2,400 units.",
            "The app is $4.99 a month.",
            "Meet at 7:15.",
            "He lives on the twenty first floor.",
            "Have you tried GPT five yet?",
            "The deadline is march third.",
            "Two plus two equals four.",
            "Five, six, seven.",
            "Five five.",
            "It's a two-way street.",
            "Take a ten-minute break.",
            "Quarter past two.",
            "Twenty past six.",
            "Two of us went.",
            "Those two are fine.",
            "The train leaves at seven fifteen.",
            "Two dozen eggs.",
            "A hundred people.",
            "I love Twenty One Pilots.",
            "Use Eleven Labs for the voice.",
            "Ten Thousand Villages has nice gifts.",
            "I watched Fifty Shades of Grey.",
            "We saw Twelve Angry Men.",
            "I watch Sixty Minutes.",
            "Let's get Five Guys for lunch.",
            "We went to Six Flags.",
            "Ten minus five is five.",
            "Ten times two is twenty.",
            "Ten minus five.",
            "At one point two people left.",
            "Oh one more thing.",
            "A hundred percent.",
            "It cost a hundred dollars.",
            "It's a couple hundred bucks.",
            "A few thousand people came.",
            "A million reasons.",
            "Half a million people.",
            "Two to three hundred people.",
            "One or two hundred people.",
        ] {
            XCTAssertEqual(SpokenNumbers.digits(in: heard), heard)
        }
        for (heard, term) in [
            ("let's get five guys for lunch", "Five Guys"),
            ("We love twenty one pilots.", "Twenty One Pilots"),
            ("I got a gift at ten thousand villages.", "Ten Thousand Villages"),
            ("I listen to nine inch nails.", "Nine Inch Nails"),
        ] {
            XCTAssertEqual(SpokenNumbers.digits(in: heard, protectedTerms: [term]), heard, term)
        }
        XCTAssertEqual(SpokenNumbers.digits(in: "We love twenty one pilots."), "We love 21 pilots.")
        XCTAssertEqual(
            SpokenNumbers.digits(in: "Five guys ordered twenty five burgers.", protectedTerms: ["Five Guys"]),
            "Five guys ordered 25 burgers."
        )
    }
}
