using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Penchant.Core
{
    /// <summary>
    /// Follows the word being typed on the on-screen keyboard, to finish it. Only that one word is remembered,
    /// only in memory, and nothing is learned or saved.
    /// </summary>
    public class Typing
    {
        static List<string> words;
        string word = "";
        bool sentenceOver;

        public string Word { get { return word; } }

        /// <summary>True after a full stop and a space, when a capital comes next.</summary>
        public bool WantsCapital { get; private set; }

        public void Type(string text)
        {
            foreach (char c in text)
            {
                if (char.IsLetter(c) || c == '\'') word += c; else word = "";
                WantsCapital = c == ' ' && (sentenceOver || WantsCapital);
                sentenceOver = c == '.' || c == '!' || c == '?';
            }
        }

        public void Backspace() { if (word.Length > 0) word = word.Substring(0, word.Length - 1); WantsCapital = sentenceOver = false; }

        /// <summary>The cursor may have gone elsewhere, so what came before no longer counts.</summary>
        public void Forget() { word = ""; WantsCapital = sentenceOver = false; }

        public List<string> Suggest(int count)
        {
            if (word.Length < 2) return new List<string>();
            bool capital = char.IsUpper(word[0]), shout = capital && word.All(c => !char.IsLower(c));
            return Words.Where(w => w.Length > word.Length && w.StartsWith(word, StringComparison.OrdinalIgnoreCase)).Take(count)
                .Select(w => shout ? w.ToUpper() : capital || w.StartsWith("i'", StringComparison.Ordinal) ? char.ToUpper(w[0]) + w.Substring(1) : w).ToList();
        }

        public static List<string> Words
        {
            get
            {
                if (words != null) return words;
                using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("words.txt")))
                    words = reader.ReadToEnd().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                return words;
            }
        }
    }
}
