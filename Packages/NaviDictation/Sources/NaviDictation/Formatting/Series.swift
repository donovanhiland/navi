import Foundation

enum Series {
    private static let plurals: Set<String> = [
        "apples", "oranges", "bananas", "grapes", "strawberries", "blueberries", "raspberries", "lemons", "limes", "peaches",
        "pears", "plums", "cherries", "mangoes", "mangos", "avocados", "tomatoes", "potatoes", "onions", "carrots", "peppers",
        "cucumbers", "mushrooms", "beans", "eggs", "cookies", "crackers", "chips", "noodles", "pickles", "olives", "nuts",
        "almonds", "walnuts", "peanuts", "bagels", "muffins", "donuts", "tortillas", "sausages", "burgers", "sandwiches",
        "shirts", "pants", "shoes", "socks", "hats", "jackets", "dogs", "cats", "birds", "chairs", "couches", "desks",
        "laptops", "tablets", "keyboards", "speakers", "cameras", "pens", "pencils", "notebooks", "batteries", "candles",
        "towels", "napkins", "forks", "knives", "spoons", "designers", "engineers", "developers", "photos", "spreadsheets",
        "folders",
    ]

    private static let uncounted: [String: Set<String>] = [
        "milk": ["bread", "tea", "coffee", "chocolate", "rice"],
        "bread": ["flour", "crackers", "chips", "sandwiches"],
        "yogurt": [],
        "cereal": ["milk"],
        "broccoli": ["cheese", "rice", "pasta", "noodles"],
    ]

    private static let modifiers: Set<String> = [
        "water", "sugar", "flour", "salt", "lettuce", "spinach", "bacon", "ham", "juice", "soda", "butter", "cheese", "coffee", "tea", "rice", "pasta", "chicken", "beef", "chocolate",
    ]

    private static let weekdays: Set<String> = [
        "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday",
    ]

    private static let months: Set<String> = [
        "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December",
    ]

    private static let colors: Set<String> = [
        "red", "orange", "yellow", "green", "blue", "purple", "pink", "black", "white", "gray", "grey", "brown",
    ]

    private static let colorPairs: Set<String> = [
        "red orange", "orange red", "yellow orange", "orange yellow", "yellow green", "green yellow", "blue green", "green blue", "blue purple", "blue gray", "blue grey", "red brown", "orange brown", "pink purple", "purple blue",
    ]

    static func isNoun(_ word: String) -> Bool {
        let word = SpokenPunctuation.fold(word)
        return plurals.contains(word) || uncounted[word] != nil || modifiers.contains(word)
    }

    static func commas(in line: String) -> String {
        var words = line.split(separator: " ", omittingEmptySubsequences: false).map(String.init)
        var index = 0
        while index < words.count {
            let end = run(in: &words, from: index, of: isNoun, apart: nounsStandApart)
                ?? run(in: &words, from: index, of: { weekdays.contains(SpokenPunctuation.fold($0)) }, apart: { _, _ in true })
                ?? run(in: &words, from: index, of: { months.contains($0) }, apart: { _, _ in true })
                ?? run(in: &words, from: index, of: { colors.contains($0) }, apart: { !colorPairs.contains($0 + " " + $1) })
            index = end ?? index + 1
        }
        return words.joined(separator: " ")
    }

    private static func nounsStandApart(_ first: String, _ second: String) -> Bool {
        let first = SpokenPunctuation.fold(first)
        if plurals.contains(first) { return true }
        guard let joins = uncounted[first] else { return false }
        return !joins.contains(SpokenPunctuation.fold(second))
    }

    private static func run(
        in words: inout [String], from start: Int, of belongs: (String) -> Bool, apart: (String, String) -> Bool
    ) -> Int? {
        var end = start
        while end < words.count, belongs(words[end]) { end += 1 }
        guard end - start >= 2, end < words.count, ["and", "or"].contains(words[end]) else { return nil }
        var last = end + 1
        if last < words.count, ["some", "a", "an"].contains(words[last]) { last += 1 }
        guard last < words.count else { return nil }
        let closing = String(words[last].reversed().drop { ".,?!;:".contains($0) }.reversed())
        guard belongs(closing) else { return nil }
        for index in start..<(end - 1) where !apart(words[index], words[index + 1]) { return nil }
        for index in start..<end { words[index] += "," }
        return last + 1
    }
}
