using System.Text;
using System.Xml;
using System.Xml.Linq;
using TextFlow.Core.Dictation;

namespace TextFlow.Core.Checker;

/// <summary>
/// The user's words and «Sugerir» rules as LanguageTool's own custom files (V0.2 H6.3): accepted words for
/// <c>spelling_custom.txt</c> and suggestions for <c>grammar_custom.xml</c>. Pure text; the server reads them at start.
/// </summary>
public static class CheckerRules
{
    /// <summary>TextFlow's own rules, the same for everybody.</summary>
    private static readonly Lazy<XElement[]> OwnRules = new(() =>
    [
        Load("PunctuationRules.xml"),
        Load("GrammarRules.xml"),
        Load("QuestionRules.xml"),
        Load("AgreementRules.xml"),
        Load("VerbRules.xml"),
        Load("ConstructionRules.xml"),
        Load("ConfusionRules.xml"),
        Load("SymbolRules.xml"),
    ]);

    /// <summary>Accepted words, one per line: the dictation vocabulary and whatever the user's rules write.</summary>
    public static string Spelling(IEnumerable<string> words, IEnumerable<WordRule> rules)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(rules);
        var accepted = words.Concat(rules.Select(r => r.To))
            .SelectMany(phrase => phrase.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Select(word => word.Normalize().Trim('.', ',', ';', ':', '¿', '?', '¡', '!', '(', ')', '"', '«', '»'))
            .Where(IsPlainWord)
            .Distinct(StringComparer.Ordinal);
        return string.Concat(accepted.Select(word => word + "\n"));
    }

    /// <summary>One LanguageTool rule per «Sugerir» rule (whole words, ignoring case), and TextFlow's own rules.</summary>
    public static string Grammar(IEnumerable<WordRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var usable = rules.Where(r => r.Mode == WordRuleMode.Suggest && IsWritable(r)).ToArray();
        var text = new StringBuilder();
        // Not indented: the blanks would end up inside the suggestions.
        using (var xml = XmlWriter.Create(new Utf8Writer(text), new XmlWriterSettings { Indent = false }))
        {
            xml.WriteStartElement("rules");
            xml.WriteAttributeString("lang", "es");
            if (usable.Length > 0) // LanguageTool does not take an empty category
            {
                xml.WriteStartElement("category");
                xml.WriteAttributeString("id", "TEXTFLOW");
                xml.WriteAttributeString("name", "Mis reglas");
                for (var i = 0; i < usable.Length; i++)
                {
                    WriteRule(xml, usable[i], i + 1);
                }

                xml.WriteEndElement();
            }

            foreach (var category in OwnRules.Value)
            {
                category.WriteTo(xml);
            }

            xml.WriteEndElement();
        }

        return text.ToString();
    }

    private static XElement Load(string name)
    {
        using var file = typeof(CheckerRules).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} is missing.");
        // Our own file: its DTD only names pieces that the rules repeat, and nothing outside it is read.
        using var reader = XmlReader.Create(file, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Parse,
            XmlResolver = null,
            IgnoreWhitespace = true,
            IgnoreComments = true,
        });
        reader.MoveToContent();
        return XElement.Load(reader);
    }

    private static void WriteRule(XmlWriter xml, WordRule rule, int number)
    {
        xml.WriteStartElement("rule");
        xml.WriteAttributeString("id", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"TEXTFLOW_{number}"));
        xml.WriteAttributeString("name", "Mi regla");
        xml.WriteStartElement("pattern");
        foreach (var token in Tokens(rule.From))
        {
            xml.WriteElementString("token", token);
        }

        xml.WriteEndElement();
        xml.WriteStartElement("message");
        xml.WriteString("Tu regla: ");
        xml.WriteElementString("suggestion", rule.To);
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    /// <summary>As LanguageTool cuts text: words, and every sign on its own.</summary>
    private static IEnumerable<string> Tokens(string phrase)
    {
        var word = new StringBuilder();
        foreach (var letter in phrase)
        {
            if (char.IsLetterOrDigit(letter) || char.IsSurrogate(letter))
            {
                word.Append(letter);
                continue;
            }

            if (word.Length > 0)
            {
                yield return word.ToString();
                word.Clear();
            }

            if (!char.IsWhiteSpace(letter))
            {
                yield return letter.ToString();
            }
        }

        if (word.Length > 0)
        {
            yield return word.ToString();
        }
    }

    /// <summary>A backslash in a suggestion is a reference to the matched words for LanguageTool, not text.</summary>
    private static bool IsWritable(WordRule rule) => !rule.To.Contains('\\') && IsXml(rule.From) && IsXml(rule.To);

    private static bool IsXml(string text)
    {
        try
        {
            XmlConvert.VerifyXmlChars(text);
            return true;
        }
        catch (XmlException)
        {
            return false; // one odd character must not stop the whole checker from starting
        }
    }

    /// <summary>«#», «/» and the like have a meaning of their own in LanguageTool's word lists.</summary>
    private static bool IsPlainWord(string word) =>
        word.Any(char.IsLetter) && word.All(c => char.IsLetterOrDigit(c) || c is '-' or '\'' or '’');

    private sealed class Utf8Writer(StringBuilder text) : StringWriter(text, System.Globalization.CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => Encoding.UTF8; // what the XML declaration says
    }
}
