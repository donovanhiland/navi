import Testing
@testable import NaviDictation

@Suite struct DictationFormatterTests {
    private func format(_ text: String, _ options: DictationFormatting = .all) -> String {
        DictationFormatter.format(text, with: options)
    }

    @Test func smallCountsStayWordsAndMeasuresBecomeDigits() {
        #expect(format("I have one idea for the launch.") == "I have one idea for the launch.")
        #expect(format("We have two options.") == "We have two options.")
        #expect(format("Three customers asked about it.") == "Three customers asked about it.")
        #expect(format("It takes five minutes.") == "It takes 5 minutes.")
        #expect(format("It's one mile away.") == "It's 1 mile away.")
        #expect(format("They want forty seats.") == "They want 40 seats.")
        #expect(format("The budget is twenty five thousand dollars.") == "The budget is $25,000.")
        #expect(format("We grew forty percent.") == "We grew 40%.")
        #expect(format("Call me at seven thirty pm.") == "Call me at 7:30 pm.")
        #expect(format("Five to ten minutes.") == "5 to 10 minutes.")
        #expect(format("Two or three people.") == "Two or three people.")
    }

    @Test func vocabularyWordsKeepTheirNumbers() {
        let options = DictationFormatting(protectedTerms: ["Five Guys"])
        #expect(format("Let's get five guys and twenty bucks.", options) == "Let's get five guys and 20 bucks.")
    }

    @Test func listsBecomeLines() {
        #expect(
            format("Next steps. First, write the tests. Second, fix the bug. Third, ship it.")
                == "Next steps.\n1. Write the tests\n2. Fix the bug\n3. Ship it"
        )
        #expect(format("To do. Number one, call mom. Number two, pay rent.") == "To do.\n1. Call mom\n2. Pay rent")
        #expect(format("Groceries, bullet, eggs, bullet, milk, bullet bread.") == "Groceries:\n- Eggs\n- Milk\n- Bread")
        #expect(format("My first point is simple.") == "My first point is simple.")
    }

    @Test func spokenPunctuationAndBreaks() {
        #expect(format("Hey comma how are you question mark.") == "Hey, how are you?")
        #expect(format("Thanks for the help period talk soon exclamation point.") == "Thanks for the help. Talk soon!")
        #expect(format("Dear team, new line, please review the PR.") == "Dear team,\nPlease review the PR.")
        #expect(format("We waited for a period of hours.") == "We waited for a period of hours.")
    }

    @Test func overlappingAddressesNeverCrash() {
        #expect(format("Email bob at acme dot com at acme dot io.") == "Email bob@acme.com at acme.io.")
        #expect(!format("Write to bob at sign acme dot com at sign acme dot io now.").isEmpty)
    }

    @Test func proseAroundDotsAndAtsStays() {
        #expect(format("Click the red dot. Log in again.") == "Click the red dot. Log in again.")
        #expect(format("That was the dot com bubble.") == "That was the dot com bubble.")
        #expect(format("The polka dot app is cute.") == "The polka dot app is cute.")
        #expect(format("Email me at acme dot com.") == "Email me at acme.com.")
        #expect(format("Send an email to the team at stripe dot com.") == "Send an email to the team at stripe.com.")
        #expect(format("Look at sign in page.") == "Look at sign in page.")
        #expect(format("I have two points to make.") == "I have two points to make.")
    }

    @Test func everyLineStartsWithACapital() {
        #expect(format("Thanks new paragraph see you soon.") == "Thanks\n\nSee you soon.")
        #expect(format("Hi new line iPhone notes are ready.") == "Hi\niPhone notes are ready.")
    }

    @Test func domainsAndEmails() {
        #expect(format("The file is called notes dot txt.") == "The file is called notes.txt.")
        #expect(format("Open app delegate dot swift.") == "Open app delegate.swift.")
        #expect(format("Go to example dot co dot uk.") == "Go to example.co.uk.")
        #expect(format("My email is donovan at example dot com.") == "My email is donovan@example.com.")
        #expect(format("Meet me at google dot com.") == "Meet me at google.com.")
        #expect(format("Connect the dot and move on.") == "Connect the dot and move on.")
        #expect(format("Write to kevin at sign navi dot app.") == "Write to kevin@navi.app.")
    }

    @Test func switchesTurnEachPartOff() {
        let text = "First, eggs. Second, milk comma twenty five dollars."
        #expect(format(text, .off) == text)
        let numbersOnly = DictationFormatting(numbers: true, lists: false, punctuation: false)
        #expect(format(text, numbersOnly) == "First, eggs. Second, milk comma $25.")
    }

    @Test func formattingWordsSkipTheModel() {
        #expect(TextCleaner.needsModel("To do number one call mom number two pay rent.", formatting: .off))
        #expect(!TextCleaner.needsModel("To do number one call mom number two pay rent.", formatting: .all))
        #expect(!TextCleaner.needsModel("To do. Number one, call mom. Number two, pay rent.", formatting: .all))
        #expect(!TextCleaner.needsModel("Open the file app delegate dot swift.", formatting: .all))
        #expect(TextCleaner.needsModel("Let's meet at 2 actually 3.", formatting: .all))
    }
}
