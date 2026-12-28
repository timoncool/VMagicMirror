#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Xml.Linq;
using NUnit.Framework;

namespace Baku.VMagicMirrorConfig.Test
{
    public class LocalizationDictionaryTests
    {
        private const string DictionaryPrefix = "LocalizationDictionaries.";
        private const string EnglishDictionary = DictionaryPrefix + "English.xaml";
        private static readonly XName KeyAttribute = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");

        private static IEnumerable<TestCaseData> Dictionaries()
        {
            return typeof(LocalizationDictionaryTests).Assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith(DictionaryPrefix, StringComparison.Ordinal))
                .OrderBy(name => name, StringComparer.Ordinal)
                .Select(name => new TestCaseData(name).SetName(
                    $"LocalizationKeys({name.Substring(DictionaryPrefix.Length)})"));
        }

        [Test]
        public void EveryGuideStepHasATitle()
        {
            var keys = ReadKeys(EnglishDictionary);
            foreach (var step in Enum.GetValues<GuideStep>())
            {
                var titleKey = step == GuideStep.Welcome ? "Guide_Welcome" : "Guide_Title_" + step;
                Assert.That(keys, Does.Contain(titleKey));
            }
        }

        [TestCaseSource(nameof(Dictionaries))]
        public void KeysMatchEnglish(string dictionaryName)
        {
            var englishKeys = ReadKeys(EnglishDictionary);
            var keys = dictionaryName == EnglishDictionary ? englishKeys : ReadKeys(dictionaryName);
            var missing = englishKeys.Except(keys, StringComparer.Ordinal);
            var extra = keys.Except(englishKeys, StringComparer.Ordinal);
            var duplicates = keys.GroupBy(key => key, StringComparer.Ordinal)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(missing, Is.Empty, "Missing keys");
                Assert.That(extra, Is.Empty, "Extra keys");
                Assert.That(duplicates, Is.Empty, "Duplicate keys");
            }
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        public void RussianResourcesLoadFromTheCompiledApplication()
        {
            var source = new Uri("/VMagicMirrorConfig;component/Resources/Russian.xaml", UriKind.Relative);
            var russian = (ResourceDictionary)Application.LoadComponent(source);
            Assert.That(russian["TopBar_Home"], Is.EqualTo("Главная"));
            Assert.That(russian["Home_TranslationNotice"], Is.EqualTo(string.Empty));
            Assert.That(russian.Count, Is.EqualTo(ReadKeys(EnglishDictionary).Length));
            using (Assert.EnterMultipleScope())
            {
                foreach (var entry in ReadEntries(DictionaryPrefix + "Russian.xaml"))
                {
                    var key = (string)entry.Attribute(KeyAttribute)!;
                    Assert.That(russian[key], Is.EqualTo(entry.Value), key);
                }
            }
        }

        [Test]
        public void RussianStringsPreserveFormattingAndDocumentationLinks()
        {
            var english = ReadEntries(EnglishDictionary).ToDictionary(e => (string)e.Attribute(KeyAttribute)!);
            var russian = ReadEntries(DictionaryPrefix + "Russian.xaml");
            using (Assert.EnterMultipleScope())
            {
                foreach (var entry in russian)
                {
                    var key = (string)entry.Attribute(KeyAttribute)!;
                    var source = english[key].Value;
                    var text = entry.Value;
                    if (key == "Home_TranslationNotice")
                    {
                        Assert.That(text, Is.Empty, key);
                        Assert.That((string?)entry.Attribute("Member"), Is.EqualTo("sys:String.Empty"), key);
                    }
                    else
                    {
                        Assert.That(string.IsNullOrWhiteSpace(text), Is.False, key);
                    }
                    Assert.That(text, Does.Not.Contain("\uFFFD"), key);
                    Assert.That(text.Count(c => c == '\n'), Is.EqualTo(source.Count(c => c == '\n')), key);
                    Assert.That(FormatItems(text), Is.EquivalentTo(FormatItems(source)), key);
                    if (key.StartsWith("URL_", StringComparison.Ordinal))
                    {
                        Assert.That(text, Is.EqualTo(source), key);
                    }
                }
            }
        }

        private static IEnumerable<string> FormatItems(string text) =>
            Regex.Matches(text, @"\{[^{}]+\}").Select(item => item.Value);

        private static IEnumerable<XElement> ReadEntries(string dictionaryName)
        {
            using var stream = typeof(LocalizationDictionaryTests).Assembly.GetManifestResourceStream(dictionaryName);
            Assert.That(stream, Is.Not.Null, $"Missing embedded dictionary: {dictionaryName}");

            return XDocument.Load(stream!).Root!.Elements();
        }

        private static string[] ReadKeys(string dictionaryName)
        {
            var keys = ReadEntries(dictionaryName)
                .Select(element => (string?)element.Attribute(KeyAttribute))
                .ToArray();
            Assert.That(keys, Is.Not.Empty, $"No resource entries in {dictionaryName}");
            Assert.That(keys, Has.None.Matches<string?>(string.IsNullOrEmpty),
                $"Resource entry without x:Key in {dictionaryName}");
            return keys.Select(key => key!).ToArray();
        }
    }
}
