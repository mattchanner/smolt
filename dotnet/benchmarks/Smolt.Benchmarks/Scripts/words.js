// Word counting: lower-casing, splitting and a map of counts, over 40,000 words.
const text = "The quick brown fox jumps over the lazy dog while the cat sleeps and the bird sings "
    + "a song about a fox a dog and a very lazy afternoon in the quiet green garden ";

function run() {
    const counts = new Map();
    for (let round = 0; round < 1000; round++) {
        for (const word of text.toLowerCase().trim().split(" ")) {
            counts.set(word, (counts.get(word) ?? 0) + 1);
        }
    }
    return counts.size * 100000 + counts.get("the");
}
