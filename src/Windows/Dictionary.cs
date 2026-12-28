using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using Penchant.Core;

namespace Penchant.Windows
{
    /// <summary>Tells words from non-words with the spelling checker that is part of Windows, in the user's language. Use it from one thread.</summary>
    class Dictionary
    {
        readonly HashSet<string> common = new HashSet<string>(Typing.Words);
        readonly System.Collections.Generic.Dictionary<string, bool> seen = new System.Collections.Generic.Dictionary<string, bool>();
        ISpellChecker checker;
        bool tried;

        public bool Common(string word) { return common.Contains(word.ToLowerInvariant()); }

        public bool Has(string word)
        {
            if (Common(word)) return true;
            bool known;
            if (seen.TryGetValue(word, out known)) return known;
            Start();
            // Names and days are only right with a capital, and people don't always write one.
            known = checker != null && (Right(word) || Right(char.ToUpper(word[0]) + word.Substring(1).ToLowerInvariant()) || Right(word.ToLowerInvariant()));
            if (seen.Count > 500) seen.Clear();
            return seen[word] = known;
        }

        void Start()
        {
            if (tried) return;
            tried = true;
            try
            {
                var factory = (ISpellCheckerFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC"), true));
                foreach (string language in new[] { CultureInfo.CurrentUICulture.Name, "en-US" })
                {
                    int supported;
                    if (language == "" || factory.IsSupported(language, out supported) != 0 || supported == 0) continue;
                    if (factory.CreateSpellChecker(language, out checker) == 0) return;
                    checker = null;
                }
            }
            catch (COMException) { }        // Windows without spelling: the short list has to do
            catch (InvalidCastException) { }
        }

        bool Right(string word)
        {
            IEnumSpellingError errors;
            ISpellingError error;
            if (checker.Check(word, out errors) != 0 || errors == null) return false;
            bool right = errors.Next(out error) != 0;
            if (error != null) Marshal.ReleaseComObject(error);
            Marshal.ReleaseComObject(errors);
            return right;
        }

        [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISpellCheckerFactory
        {
            [PreserveSig] int SupportedLanguages([MarshalAs(UnmanagedType.IUnknown)] out object languages);
            [PreserveSig] int IsSupported([MarshalAs(UnmanagedType.LPWStr)] string language, out int supported);
            [PreserveSig] int CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string language, out ISpellChecker checker);
        }

        [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISpellChecker
        {
            [PreserveSig] int LanguageTag([MarshalAs(UnmanagedType.LPWStr)] out string tag);
            [PreserveSig] int Check([MarshalAs(UnmanagedType.LPWStr)] string text, out IEnumSpellingError errors);
        }

        [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumSpellingError { [PreserveSig] int Next(out ISpellingError error); }

        [ComImport, Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISpellingError { }
    }
}
