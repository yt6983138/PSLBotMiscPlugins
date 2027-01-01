using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using System.Text;

namespace LocalizationTool.Weblate;

/// <summary>A translation with errors, to be reported on its Weblate string.</summary>
/// <param name="Messages">The problem messages, ordinally sorted.</param>
/// <param name="Hash">Identifies the version of the text with these problems; see <see cref="ComputeHash"/>.</param>
public sealed record CheckFinding(string Language, string Key, long UnitId, string WebUrl, IReadOnlyList<string> Messages, string Hash)
{
	/// <summary>Starts the last line of a bot comment; also what the open bot comments are searched by.</summary>
	public const string MarkerName = "validator-id";

	/// <summary>
	/// The first 12 hex characters of SHA-256 over the problem messages and the text, with line breaks unified so that
	/// the result does not depend on the machine.
	/// </summary>
	/// <remarks>
	/// The unit ID identifies the string but not the version of its text, and the bot's comments are its only memory
	/// between runs, so the hash in a comment says what was reported. The messages are included because a change of the
	/// English text can cause a new problem without the translation changing.
	/// </remarks>
	/// <param name="messages">Ordinally sorted.</param>
	public static string ComputeHash(IReadOnlyList<string> messages, string text)
	{
		string data = string.Join('\n', [.. messages, text]).ReplaceLineEndings("\n");
		return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(data)))[..12];
	}

	/// <summary>The comment for this string.</summary>
	public string BuildComment()
	{
		const string Header = "**Automatic check failed.** This translation will not be used in the bot until it is fixed.\n\n";
		string footer = "\nPlease correct the text. You can then resolve this comment, or leave that to the maintainer.\n\n"
			+ $"`{MarkerName}: {this.Hash}`";

		// Weblate accepts at most 1000 characters. A string has at most two errors today (length, and either syntax or
		// placeholders), so 300 per message fits. If it ever does not, Weblate rejects the comment and the run lists it as failed
		return Header + string.Concat(this.Messages.Select(x => $"- {WeblateMarkdown.Code(x)}\n")) + footer;
	}
}

/// <summary>A string that only the owner is told about.</summary>
/// <param name="WebUrl">Null when the problem is not about one string.</param>
public sealed record OwnerFinding(Problem Problem, string? WebUrl);

/// <summary>A string with an open bot comment that passes now.</summary>
public sealed record FixedString(string Language, string Key, string WebUrl);

/// <summary>What a run found, before anything is written to Weblate.</summary>
/// <param name="ToPost">Failing translations without a comment for their current text, within the limit.</param>
public sealed record WeblateCheckResult(
	IReadOnlyList<CheckFinding> ToPost,
	IReadOnlyList<CheckFinding> AlreadyReported,
	IReadOnlyList<CheckFinding> OverLimit,
	IReadOnlyList<FixedString> FixedButOpen,
	IReadOnlyList<OwnerFinding> OwnerOnly)
{
	/// <summary>
	/// Validates the current Weblate text of the component: reads and validates everything and decides what to comment on.
	/// Sends only GET requests; posting is up to the caller.
	/// </summary>
	/// <remarks>Throws on a failed request or unusable data, so that nothing is posted based on partial data.</remarks>
	public static async Task<WeblateCheckResult> PrepareAsync(
		WeblateClient client,
		int maxComments,
		ILogger logger,
		CancellationToken cancellationToken)
	{
		// the data comes from the API and not the pushed files, because it has the unit IDs and the newest text.
		// Anything unexpected throws, so nothing is posted based on partial data.
		// (a "translation" is one language of the component, a "unit" is one key in one language, see WeblateSkip.LoadAllAsync)

		// 1. load the component's languages and check that en-US is the source
		string englishCode = Language.EnglishUS.Code;
		Dictionary<string, WeblateTranslation> translations = (await client.ListTranslationsAsync(cancellationToken))
			.ToDictionary(x => x.Url, StringComparer.Ordinal);
		if (!translations.Values.Any(x => x.LanguageCode == englishCode)
			|| translations.Values.Any(x => x.IsSource && x.LanguageCode != englishCode))
		{
			throw new WeblateException($"The component has no {englishCode} translation as its source.");
		}

		// 2. load every language's units into the same shape as the local files,
		// remembering the unit per language and key for its ID and link
		Dictionary<string, FlatLanguageFile> files = [with(StringComparer.Ordinal)];
		Dictionary<(string Language, string Key), WeblateUnit> units = [];
		List<Problem> problems = [];
		HashSet<string> codes = [with(StringComparer.Ordinal)];
		foreach (WeblateTranslation translation in translations.Values.OrderBy(x => x.LanguageCode, StringComparer.Ordinal))
		{
			string code = translation.LanguageCode;
			if (string.IsNullOrEmpty(code))
				throw new WeblateException($"Cannot tell the language of the file of a translation: {translation.Url}");

			if (!codes.Add(code))
				throw new WeblateException($"More than one translation has the language code {code}.");

			// Same policy as build-csv: unknown language codes are skipped and reported, not fatal.
			if (!Language.TryFromCode(code, out _))
			{
				problems.Add(new(Severity.Warning, code, "(file)", "unknown language code; file skipped"));
				continue;
			}

			FlatLanguageFile file = [];
			foreach (WeblateUnit unit in await client.ListUnitsAsync(translation, cancellationToken))
			{
				if (unit.Context.Length == 0)
					throw new WeblateException($"Cannot tell the key of a string: {unit.WebUrl}");

				// The language files have no plurals; validating only the first form would hide the others.
				if (unit.Target.Count > 1)
					throw new WeblateException($"Unexpected plural string: {unit.WebUrl}");

				// Untranslated strings have a blank text, which the validator ignores as it does in the files.
				if (!file.TryAdd(unit.Context, unit.Text))
					throw new WeblateException($"The key of a string is not unique: {unit.WebUrl}");

				units[(code, unit.Context)] = unit;
			}
			files[code] = file;
			logger.LogInformation("Loaded {Language}: {Count} strings", code, file.Count);
		}
		// Without English every translation would pass.
		if (files[englishCode].Count == 0)
			throw new WeblateException($"The {englishCode} translation has no strings.");

		// 3. validate with the same rules as build-csv
		problems.AddRange(TranslationValidator.ValidateAgainstDefaults(files, logger));

		// 4. split the problems: errors in translations go to the translator as a comment,
		// everything else (warnings, English) only to the owner

		// the check of these keys is incomplete: a translation cannot be compared with English that does not parse
		HashSet<string> brokenEnglish = problems
			.Where(x => x.Severity == Severity.Error && x.Language == englishCode)
			.Select(x => x.Key)
			.ToHashSet(StringComparer.Ordinal);
		bool ForTranslator(Problem problem)
			=> problem.Severity == Severity.Error && problem.Language != englishCode;

		List<OwnerFinding> ownerOnly = problems
			.Where(x => !ForTranslator(x))
			.Select(x => new OwnerFinding(x, units.GetValueOrDefault((x.Language, x.Key))?.WebUrl))
			.OrderBy(x => x.Problem.Severity)
			.ThenBy(x => x.Problem.Language == englishCode ? 0 : 1)
			.ThenBy(x => x.Problem.Language, StringComparer.Ordinal)
			.ThenBy(x => x.Problem.Key, StringComparer.Ordinal)
			.ThenBy(x => x.Problem.Message, StringComparer.Ordinal)
			.ToList();

		// 5. per failing string, read its comments and decide: already reported, to post, or over the limit.
		// The marker is "validator-id: <hash>" over messages and text (see CheckFinding.ComputeHash), so changed text
		// or problems give a new comment and the same text with the same problems never gets two
		List<CheckFinding> toPost = [];
		List<CheckFinding> alreadyReported = [];
		List<CheckFinding> overLimit = [];
		HashSet<long> failing = [];
		foreach (IGrouping<(string Language, string Key), Problem> group in problems
			.Where(ForTranslator)
			.GroupBy(x => (x.Language, x.Key))
			.OrderBy(x => x.Key.Language, StringComparer.Ordinal)
			.ThenBy(x => x.Key.Key, StringComparer.Ordinal))
		{
			WeblateUnit unit = units[group.Key];
			failing.Add(unit.Id);
			List<string> messages = group.Select(x => x.Message).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
			CheckFinding finding = new(group.Key.Language, group.Key.Key, unit.Id, unit.WebUrl, messages,
				CheckFinding.ComputeHash(messages, unit.Text));

			// listing a unit's comments returns resolved ones too, which is wanted here
			string marker = $"{CheckFinding.MarkerName}: {finding.Hash}";
			List<WeblateComment> comments = await client.ListCommentsAsync(unit.Id, cancellationToken);
			if (comments.Any(x => x.Text.Contains(marker, StringComparison.Ordinal)))
				alreadyReported.Add(finding);
			else if (toPost.Count < maxComments)
				toPost.Add(finding);
			else
				overLimit.Add(finding);
		}

		// 6. find strings that pass now but still have an open bot comment. The search only returns unresolved comments.
		// The API cannot resolve comments, so these are listed for the owner to resolve by hand.
		// Keys whose English is broken are left out, since they were not fully checked
		List<FixedString> fixedButOpen = [];
		foreach (WeblateUnit unit in await client.SearchUnitsAsync($"comment:\"{CheckFinding.MarkerName}\"", cancellationToken))
		{
			if (!translations.TryGetValue(unit.TranslationUrl, out WeblateTranslation? translation))
				throw new WeblateException($"Cannot tell the language of a commented string: {unit.WebUrl}");

			// only strings that were validated in full can be said to pass
			if (translation.LanguageCode != englishCode
				&& files.ContainsKey(translation.LanguageCode)
				&& !brokenEnglish.Contains(unit.Context)
				&& !failing.Contains(unit.Id))
			{
				fixedButOpen.Add(new(translation.LanguageCode, unit.Context, unit.WebUrl));
			}
		}
		fixedButOpen = fixedButOpen
			.OrderBy(x => x.Language, StringComparer.Ordinal)
			.ThenBy(x => x.Key, StringComparer.Ordinal)
			.ToList();

		// 7. log the totals and return
		logger.LogInformation("Weblate check: {ToPost} to post, {Reported} already reported, {Over} over the limit, {Fixed} fixed but open",
			toPost.Count, alreadyReported.Count, overLimit.Count, fixedButOpen.Count);
		return new(toPost, alreadyReported, overLimit, fixedButOpen, ownerOnly);
	}

	/// <summary>The Markdown summary of the run.</summary>
	/// <param name="post">Whether this run was allowed to write.</param>
	/// <param name="attempted">How many of <see cref="ToPost"/>, from the start, were posted or rejected.</param>
	/// <param name="rejected">Unit ID to the reason Weblate did not take the comment.</param>
	/// <param name="failure">Why posting stopped early, or null.</param>
	public string BuildSummary(
		bool post,
		int attempted,
		IReadOnlyDictionary<long, string> rejected,
		string? failure)
	{
		StringBuilder sb = new();
		sb.Append("## Weblate check\n\n");
		if (post)
		{
			AppendFindings(sb, "Posted", this.ToPost.Take(attempted).Where(x => !rejected.ContainsKey(x.UnitId)).ToList());
			AppendSection(sb, "Failed", this.ToPost
				.Where(x => rejected.ContainsKey(x.UnitId))
				.Select(x => $"{WeblateMarkdown.Code(x.Language)} {WeblateMarkdown.Code(x.Key)} ([open]({WeblateMarkdown.Link(x.WebUrl)})): "
					+ WeblateMarkdown.Code(rejected[x.UnitId]))
				.ToList());
			if (failure is not null)
			{
				sb.Append($"Posting failed and stopped: {WeblateMarkdown.Code(failure)}\n\n");
				AppendFindings(sb, "Not posted", this.ToPost.Skip(attempted).ToList());
			}
		}
		else
		{
			sb.Append("Dry run: nothing was posted.\n\n");
			AppendFindings(sb, "Would post", this.ToPost);
		}
		AppendFindings(sb, "Already reported", this.AlreadyReported);
		AppendFindings(sb, "Over the limit", this.OverLimit);
		AppendSection(sb, "Fixed but still open (resolve these comments)", this.FixedButOpen
			.Select(x => $"{WeblateMarkdown.Code(x.Language)} {WeblateMarkdown.Code(x.Key)} ([open]({WeblateMarkdown.Link(x.WebUrl)}))")
			.ToList());
		AppendSection(sb, "For the maintainer only", this.OwnerOnly
			.Select(x => $"{x.Problem.Severity} {WeblateMarkdown.Code(x.Problem.Language)} {WeblateMarkdown.Code(x.Problem.Key)}: "
				+ WeblateMarkdown.Code(x.Problem.Message)
				+ (x.WebUrl is null ? "" : $" ([open]({WeblateMarkdown.Link(x.WebUrl)}))"))
			.ToList());
		return sb.ToString();
	}

	private static void AppendFindings(StringBuilder sb, string title, IReadOnlyList<CheckFinding> findings)
		=> AppendSection(sb, title, findings
			.Select(x => $"{WeblateMarkdown.Code(x.Language)} {WeblateMarkdown.Code(x.Key)} ([open]({WeblateMarkdown.Link(x.WebUrl)})): "
				+ string.Join("; ", x.Messages.Select(message => WeblateMarkdown.Code(message))))
			.ToList());

	private static void AppendSection(StringBuilder sb, string title, IReadOnlyList<string> lines)
	{
		sb.Append($"### {title} ({lines.Count})\n\n");
		if (lines.Count == 0)
			sb.Append("None.\n");

		foreach (string line in lines)
		{
			sb.Append($"- {line}\n");
		}
		sb.Append('\n');
	}
}
