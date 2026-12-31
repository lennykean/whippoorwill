using NUnit.Framework;

using Whippoorwill.Core;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class StringExtensionsTests
{
    [TestCase("", "\"\"")]
    [TestCase("Größe 🐦 日本", "\"Größe 🐦 日本\"")]
    [TestCase("a \"b\" \\ c", "\"a \\\"b\\\" \\\\ c\"")]
    [TestCase("one\r\ntwo\t3", "\"one\\r\\ntwo\\t3\"")]
    [TestCase("\0\u001b\u2028\u0085", "\"\\u0000\\u001b\\u2028\\u0085\"")]
    public void Quote_KeepsTextOnOneLine_AndReadable(string text, string expected)
    {
        Assert.That(text.Quote(), Is.EqualTo(expected));
    }
}
