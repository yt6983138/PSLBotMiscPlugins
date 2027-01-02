using System.Text.Json.Serialization;

namespace LocalizationTool.Weblate;

/// <summary>One language of the component.</summary>
/// <param name="Url">API URL; equals <see cref="WeblateUnit.TranslationUrl"/> of its units.</param>
public sealed record WeblateTranslation(
	[property: JsonPropertyName("url")] string Url,
	[property: JsonPropertyName("filename")] string Filename,
	[property: JsonPropertyName("is_source")] bool IsSource,
	[property: JsonPropertyName("language")] WeblateLanguage WeblateLanguage)
{
	/// <summary>The bot's language code, taken from the file name (<c>UX/zh-CN.json</c> is <c>zh-CN</c>), not Weblate's code.</summary>
	public string LanguageCode => Path.GetFileNameWithoutExtension(this.Filename);
}

/// <param name="Code">Weblate's code of the language, which its <c>language:</c> search matches.</param>
public sealed record WeblateLanguage([property: JsonPropertyName("code")] string Code);

/// <summary>One string in one language.</summary>
/// <param name="Context">The JSON key.</param>
/// <param name="Target">Plural forms of the text.</param>
/// <param name="TranslationUrl">API URL of the <see cref="WeblateTranslation"/> this belongs to.</param>
/// <param name="Source">Plural forms of the English text.</param>
public sealed record WeblateUnit(
	[property: JsonPropertyName("id")] long Id,
	[property: JsonPropertyName("context")] string Context,
	[property: JsonPropertyName("target")] IReadOnlyList<string> Target,
	[property: JsonPropertyName("web_url")] string WebUrl,
	[property: JsonPropertyName("translation")] string TranslationUrl,
	[property: JsonPropertyName("source")] IReadOnlyList<string> Source)
{
	/// <summary>The current text; the language files have no plurals.</summary>
	public string Text => this.Target.Count > 0 ? this.Target[0] ?? "" : "";

	/// <summary>The current English text.</summary>
	public string SourceText => this.Source.Count > 0 ? this.Source[0] ?? "" : "";
}

/// <param name="Text">Markdown source of the comment.</param>
public sealed record WeblateComment([property: JsonPropertyName("comment")] string Text);

internal sealed record WeblatePage<T>(
	[property: JsonPropertyName("next")] string? Next,
	[property: JsonPropertyName("results")] IReadOnlyList<T> Results);
