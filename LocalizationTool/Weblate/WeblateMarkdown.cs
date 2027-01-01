namespace LocalizationTool.Weblate;

/// <summary>The Markdown pieces of the Weblate comment and the run summary.</summary>
public static class WeblateMarkdown
{
	private const int MaxCodeLength = 300;

	/// <summary>
	/// Puts text into a one-line code span, cut to 300 characters (without the backticks).
	/// </summary>
	public static string Code(string text)
	{
		text = text.ReplaceLineEndings(" ").Replace('`', '\'');
		if (text.Length > MaxCodeLength)
			text = text[..(char.IsHighSurrogate(text[MaxCodeLength - 2]) ? MaxCodeLength - 2 : MaxCodeLength - 1)] + "...";

		return $"`{text}`";
	}

	public static string Link(string url) => $"<{url.ReplaceLineEndings("").Replace("<", "%3C").Replace(">", "%3E")}>";
}
