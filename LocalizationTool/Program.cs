using Microsoft.Extensions.Logging;
using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LocalizationTool;

public static class Program
{
	private const string TokenVariable = "WEBLATE_TOKEN";

	public static async Task<int> Main(string[] args)
	{
		Option<bool> verboseOption = new("--verbose")
		{
			Description = "Log at Debug level instead of Information (logs go to stderr).",
			Recursive = true
		};

		#region Export
		// add missing default keys to en-US.json
		Option<DirectoryInfo> exportOutOption = new("--out")
		{
			Description = "Directory containing the language files.",
			Required = true
		};
		Option<FileInfo?> exportSummaryOption = new("--summary")
		{
			Description = "Markdown file to append the export summary to."
		};
		Command exportCommand = new("export", "Add missing en-US keys from code to the language file.")
		{
			exportOutOption,
			exportSummaryOption
		};
		exportCommand.SetAction(parseResult => Run("export", parseResult.GetValue(verboseOption), logger => Export(
			parseResult.GetRequiredValue(exportOutOption),
			parseResult.GetValue(exportSummaryOption),
			logger)));
		#endregion

		#region Import CSV
		// one-time migration of the upload CSV into flat <lang>.json files
		Option<FileInfo> importCsvOption = new("--csv")
		{
			Description = "Upload CSV (Key,<lang>,... layout of /csv-to-localization).",
			Required = true
		};
		Option<DirectoryInfo> importOutOption = new("--out")
		{
			Description = "Directory to write the language files to.",
			Required = true
		};
		Command importCommand = new("import-csv",
			"One-time migration: write one flat <lang>.json per CSV language column. Existing files in --out are replaced. Keys not in the code defaults are imported too and reported as a warning.")
		{
			importCsvOption,
			importOutOption
		};
		importCommand.SetAction(parseResult => Run("import-csv", parseResult.GetValue(verboseOption), logger => ImportCsv(
			parseResult.GetRequiredValue(importCsvOption),
			parseResult.GetRequiredValue(importOutOption),
			logger)));
		#endregion

		#region Build CSV
		// validate the flat language files and build the upload CSV
		Option<DirectoryInfo> buildInOption = new("--in")
		{
			Description = "Directory containing the flat <lang>.json files (en-US.json is required).",
			Required = true
		};
		Option<FileInfo> buildOutOption = new("--out")
		{
			Description = "Upload CSV to write (Key,<lang>,... layout of /csv-to-localization). Translations with errors are left blank, and the import removes the text of a blank cell. A language without a readable file gets no column. Not written when en-US.json is missing, unreadable or has an error.",
			Required = true
		};
		Option<bool> buildWeblateSkipsOption = new("--weblate-skips")
		{
			Description = $"Also leave out translations marked !skip in Weblate. Uses the network and needs {TokenVariable}. No CSV is written if Weblate fails."
		};
		Command buildCommand = new("build-csv", "Validate the flat language files and build the upload CSV.")
		{
			buildInOption,
			buildOutOption,
			buildWeblateSkipsOption
		};
		buildCommand.SetAction((parseResult, cancellationToken) => RunAsync("build-csv", parseResult.GetValue(verboseOption), logger => BuildCsvAsync(
			parseResult.GetRequiredValue(buildInOption),
			parseResult.GetRequiredValue(buildOutOption),
			parseResult.GetValue(buildWeblateSkipsOption),
			logger,
			cancellationToken)));
		#endregion

		#region Weblate check
		// validate the pushed language files and comment in Weblate on failing strings
		Option<DirectoryInfo> checkInOption = new("--in")
		{
			Description = "Directory containing the flat <lang>.json files as Weblate pushed them (en-US.json is required).",
			Required = true
		};
		Option<bool> checkPostOption = new("--post")
		{
			Description = $"Post the comments; needs {TokenVariable}. Without it this is a dry run that only reads."
		};
		Option<int> checkMaxCommentsOption = new("--max-comments")
		{
			Description = "Most comments to post in one run.",
			DefaultValueFactory = _ => 50
		};
		Option<FileInfo?> checkSummaryOption = new("--summary")
		{
			Description = "Markdown file to append the check summary to."
		};
		Command checkCommand = new("weblate-check", "Validate the pushed language files and comment in Weblate on failing strings. Uses the network.")
		{
			checkInOption,
			checkPostOption,
			checkMaxCommentsOption,
			checkSummaryOption
		};
		checkCommand.SetAction((parseResult, cancellationToken) => RunAsync("weblate-check", parseResult.GetValue(verboseOption), logger => WeblateCheckAsync(
			parseResult.GetRequiredValue(checkInOption),
			parseResult.GetValue(checkPostOption),
			parseResult.GetValue(checkMaxCommentsOption),
			parseResult.GetValue(checkSummaryOption),
			logger,
			cancellationToken)));
		#endregion

		RootCommand root = new("Weblate localization tooling")
		{
			Subcommands = { exportCommand, importCommand, buildCommand, checkCommand }
		};

		root.Options.Add(verboseOption);

		return await root.Parse(args).InvokeAsync();
	}

	private static int Run(string commandName, bool verbose, Func<ILogger, int> action)
	{
		return RunAsync(commandName, verbose, logger => Task.FromResult(action(logger))).GetAwaiter().GetResult();
	}

	/// <summary>Creates the stderr logger (stdout is reserved for reports), logs the command and turns unexpected exceptions into exit code 1.</summary>
	private static async Task<int> RunAsync(string commandName, bool verbose, Func<ILogger, Task<int>> action)
	{
		using ILoggerFactory factory = LoggerFactory.Create(builder => builder
			.SetMinimumLevel(verbose ? LogLevel.Debug : LogLevel.Information)
			.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace));
		ILogger logger = factory.CreateLogger("LocalizationTool");
		logger.LogInformation("Command {Command} started", commandName);
		try
		{
			int exitCode = await action(logger);
			logger.LogInformation("Command {Command} finished with exit code {ExitCode}", commandName, exitCode);
			return exitCode;
		}
		catch (Exception ex)
		{
			logger.LogError(ex, "Command {Command} failed with an unexpected error", commandName);
			return 1;
		}
	}

	private static async Task<int> BuildCsvAsync(DirectoryInfo inDir, FileInfo outFile, bool weblateSkips, ILogger logger, CancellationToken cancellationToken)
	{
		string englishCode = Language.EnglishUS.Code;
		(Dictionary<string, FlatLanguageFile> files, List<Problem> problems) = LoadLanguageFiles(inDir, logger);
		// An unreadable English file is already reported; Validate would report it again as not loaded.
		if (!problems.Any(x => x.Language == englishCode))
			problems.AddRange(TranslationValidator.ValidateAgainstDefaults(files, logger));

		int errors = problems.Count(x => x.Severity == Severity.Error);
		logger.LogInformation("Validated {FileCount} language files: {Errors} error(s), {Warnings} warning(s)",
			files.Count, errors, problems.Count(x => x.Severity == Severity.Warning));
		Console.Write(TranslationValidator.FormatReport(problems));
		// Only English stops the build: translations are compared with it, and without it there are no keys.
		int englishErrors = problems.Count(x => x.Severity == Severity.Error && x.Language == englishCode);
		if (englishErrors > 0)
			return NoCsv(outFile, $"{englishErrors} error(s) in {englishCode}; no CSV written. Fix the English text first.");

		// Keys: everything in en-US.json (orphaned keys not in code included, they are harmless); translation keys
		// without English text were already excluded and reported. Columns: the Language values with a readable file; the
		// import removes the text of a blank cell, so a column blanked by a failure would wipe that language.
		List<string> allCodes = Enum.GetValues<Language>().Select(x => x.Code).ToList();
		List<string> codes = allCodes.Where(files.ContainsKey).ToList();

		List<WeblateSkip> skips = [];
		if (weblateSkips)
		{
			try
			{
				skips = await LoadWeblateSkipsAsync(logger, cancellationToken);
			}
			catch (Exception ex)
			{
				logger.LogError(ex, "Cannot read the !skip comments from Weblate");
				return NoCsv(outFile, $"Cannot read the !skip comments from Weblate: {ex.Message}\nNo CSV written.");
			}
		}
		// A skip without a CSV cell (stale checkout, unknown language) has nothing to hold back, but is still listed.
		ILookup<bool, WeblateSkip> applicable = skips
			.ToLookup(x => codes.Contains(x.Language) && files[englishCode].ContainsKey(x.Key));

		// A language without a column has nothing to hold back; the import leaves it alone.
		List<HeldBack> heldBack = HeldBack.Collect(problems.Where(x => codes.Contains(x.Language)), applicable[true]);
		Console.Write(HeldBack.Format(heldBack));
		if (weblateSkips)
			Console.Write(WeblateSkip.Format("Skipped in Weblate but not in this CSV (unknown language, language without a column, or key not in en-US.json)", applicable[false].ToList()));
		else
			Console.Write("Weblate skips were not applied (--weblate-skips not given).\n");

		List<string> leftOut = allCodes.Except(codes).ToList();
		if (leftOut.Count > 0)
			Console.Write($"Columns left out, file missing or unreadable ({leftOut.Count}): {string.Join(", ", leftOut)}\nThe import leaves these languages as they are.\n");

		HashSet<(string Language, string Key)> blankCells = heldBack.Select(x => (x.Language, x.Key)).ToHashSet();

		LocalizationCsv table = new(
			codes,
			files[englishCode].Keys.Select(key => new LocalizationCsv.Row(key,
				codes.Select(code =>
					!blankCells.Contains((code, key))
					&& files[code].TryGetValue(key, out string? value)
					&& value is not null ? value : "").ToList())));
		string csv = await table.SerializeAsCsvAsync();

		string? directory = Path.GetDirectoryName(Path.GetFullPath(outFile.FullName));
		if (directory is not null) Directory.CreateDirectory(directory);
		File.WriteAllText(outFile.FullName, csv, new UTF8Encoding(false));
		Console.Write($"{outFile.FullName}: {files[englishCode].Count} keys, {codes.Count} language columns\n");
		return 0;
	}

	/// <summary>Reads every <c>{languageCode}.json</c> of the directory.</summary>
	/// <returns>The readable files by language code, and a problem for every file that was left out.</returns>
	private static (Dictionary<string, FlatLanguageFile> Files, List<Problem> Problems) LoadLanguageFiles(DirectoryInfo inDir, ILogger logger)
	{
		Dictionary<string, FlatLanguageFile> files = [with(StringComparer.Ordinal)];
		List<Problem> problems = [];
		foreach (string path in Directory.GetFiles(inDir.FullName, "*.json").Order(StringComparer.Ordinal))
		{
			string name = Path.GetFileNameWithoutExtension(path);
			logger.LogDebug("Reading {Path}", path);
			// Same policy as import-csv: unknown language codes are skipped and reported, not fatal.
			if (!Language.TryFromCode(name, out _))
			{
				problems.Add(new(Severity.Warning, name, "(file)", "unknown language code; file skipped"));
				continue;
			}
			try
			{
				files[name] = FlatLanguageFile.ReadFrom(path);
				logger.LogInformation("Loaded {Language}: {Count} keys", name, files[name].Count);
			}
			catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
			{
				problems.Add(new(Severity.Error, name, "(file)", "cannot read flat language file: " + ex.Message));
			}
		}
		return (files, problems);
	}

	/// <summary>Reports a failed build, warning about a CSV of an earlier run that could be taken for the result.</summary>
	private static int NoCsv(FileInfo outFile, string message)
	{
		Console.Write(message + "\n");
		if (File.Exists(outFile.FullName))
			Console.Write($"{outFile.FullName} is left over from an earlier run; do not upload it.\n");

		return 1;
	}

	private static async Task<List<WeblateSkip>> LoadWeblateSkipsAsync(ILogger logger, CancellationToken cancellationToken)
	{
		WeblateConfig config = WeblateConfig.Load();
		if (config.UsersAllowedToSkip.Count == 0)
			throw new InvalidDataException($"UsersAllowedToSkip in {WeblateConfig.FileName} is empty; add your Weblate username.");

		// Anonymous users cannot see comment authors, so the allowed users' skips would silently not count.
		string? token = Environment.GetEnvironmentVariable(TokenVariable);
		if (string.IsNullOrWhiteSpace(token))
			throw new InvalidOperationException($"The environment variable {TokenVariable} is not set.");

		using WeblateClient client = new(config, token);
		return await WeblateSkip.LoadAllAsync(client, config.UsersAllowedToSkip, logger, cancellationToken);
	}

	private static async Task<int> WeblateCheckAsync(DirectoryInfo inDir, bool post, int maxComments, FileInfo? summary, ILogger logger, CancellationToken cancellationToken)
	{
		// Problem messages are hashed, so they must not depend on the machine's language.
		CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
		CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

		string? token = Environment.GetEnvironmentVariable(TokenVariable);
		string? invalid = maxComments < 0 ? "--max-comments cannot be negative."
			: post && string.IsNullOrWhiteSpace(token) ? $"--post needs the environment variable {TokenVariable}."
			: null;
		if (invalid is not null)
		{
			WriteCheckSummary(summary, $"## Weblate check failed\n\nNothing was posted: {invalid}\n\n");
			return 1;
		}

		WeblateClient? client = null;
		WeblateCheckResult result;
		// A file that could not be read was not checked, so the run fails after reporting the others.
		bool unreadable;
		try
		{
			(Dictionary<string, FlatLanguageFile> files, List<Problem> fileProblems) = LoadLanguageFiles(inDir, logger);
			unreadable = fileProblems.Any(x => x.Severity == Severity.Error);
			client = new(WeblateConfig.Load(), token);
			// Only reads; the one write is below.
			result = await WeblateCheckResult.PrepareAsync(client, files, fileProblems, maxComments, logger, cancellationToken);
		}
		catch (Exception ex)
		{
			client?.Dispose();
			logger.LogError(ex, "Cannot check the Weblate strings");
			WriteCheckSummary(summary, $"## Weblate check failed\n\nNothing was posted: {WeblateMarkdown.Code(ex.Message)}\n\n");
			return 1;
		}

		// ToPost is within --max-comments, so failed attempts count towards the limit too.
		int attempted = 0;
		Dictionary<long, string> rejected = [];
		string? failure = null;
		using (client)
		{
			if (post)
			{
				try
				{
					foreach (CheckFinding finding in result.ToPost)
					{
						try
						{
							await client.PostCommentAsync(finding.UnitId, finding.BuildComment(), cancellationToken);
						}
						// These are about one string; the others may still work.
						catch (WeblateException ex) when (ex.StatusCode is 400 or 403 or 404 or 503)
						{
							await Task.Delay(500, cancellationToken); // avoid flooding Weblate with the next comment

							logger.LogError(ex, "Weblate rejected the comment on {Url}", finding.WebUrl);
							rejected[finding.UnitId] = ex.Message;
						}
						attempted++;
					}
				}
				catch (Exception ex)
				{
					logger.LogError(ex, "Posting stopped after {Count} attempt(s)", attempted);
					failure = ex.Message;
				}
			}
			else
			{
				foreach (CheckFinding finding in result.ToPost)
				{
					Console.Write($"Would post on {finding.WebUrl}:\n{finding.BuildComment()}\n\n");
				}
			}
		}

		WriteCheckSummary(summary, result.BuildSummary(post, attempted, rejected, failure));
		return failure is null && rejected.Count == 0 && !unreadable ? 0 : 1;
	}

	private static void WriteCheckSummary(FileInfo? summary, string markdown)
	{
		Console.Write(markdown);
		if (summary is not null)
			File.AppendAllText(summary.FullName, markdown, new UTF8Encoding(false));
	}

	private static int ImportCsv(FileInfo csv, DirectoryInfo outDir, ILogger logger)
	{
		LocalizationCsv parsed = LocalizationCsv.ReadFrom(csv.FullName);
		logger.LogInformation("Read {Path}: {Rows} rows, {Columns} language columns", csv.FullName, parsed.Rows.Count(), parsed.LanguageCodes.Count);
		LocalizationManager defaults = LocalizationService.CreateDefaults();

		List<string> unknownKeys = [];
		List<string> invalidHeaders = [];
		List<string> duplicateHeaders = [];
		HashSet<string> seenCodes = [with(StringComparer.Ordinal)];
		Dictionary<int, FlatLanguageFile> columns = [];
		for (int i = 0; i < parsed.LanguageCodes.Count; i++)
		{
			// /csv-to-localization resolves the header via Language.FromCode, which throws on unknown codes;
			// here such columns are skipped and reported instead.
			if (!Language.TryFromCode(parsed.LanguageCodes[i], out _))
			{
				invalidHeaders.Add(parsed.LanguageCodes[i]);
				continue;
			}
			// Only the first column of a duplicated code is processed.
			if (!seenCodes.Add(parsed.LanguageCodes[i]))
			{
				duplicateHeaders.Add(parsed.LanguageCodes[i]);
				continue;
			}
			columns[i] = [];
		}

		foreach (LocalizationCsv.Row row in parsed.Rows)
		{
			// Keys missing from the code defaults are still imported; they are only reported as a warning.
			if (!defaults.TryGet(row.Key, out _)) unknownKeys.Add(row.Key);
			foreach (KeyValuePair<int, FlatLanguageFile> column in columns)
			{
				string value = row.Texts[column.Key];
				if (LocalizationCsv.IsBlank(value)) continue;

				column.Value[row.Key] = value;
			}
		}

		StringBuilder sb = new();
		foreach (KeyValuePair<int, FlatLanguageFile> column in columns)
		{
			string path = Path.Combine(outDir.FullName, $"{parsed.LanguageCodes[column.Key]}.json");
			column.Value.WriteTo(path);
			logger.LogInformation("Wrote {Path}: {Count} keys", path, column.Value.Count);
			sb.Append($"{path}: {column.Value.Count} keys\n");
		}
		sb.Append($"Skipped columns, unknown language code ({invalidHeaders.Count}):\n");
		foreach (string header in invalidHeaders)
		{
			sb.Append($"  '{header}'\n");
		}
		sb.Append($"Skipped columns, duplicate language code ({duplicateHeaders.Count}):\n");
		foreach (string header in duplicateHeaders)
		{
			sb.Append($"  '{header}'\n");
		}
		unknownKeys = unknownKeys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
		sb.Append($"Warning: {unknownKeys.Count} keys are not in code defaults (imported anyway; may be read at runtime by plugins, e.g. blacklist service):\n");
		foreach (string key in unknownKeys)
		{
			sb.Append($"  {key}\n");
		}
		Console.Write(sb.ToString());
		return 0;
	}

	private static int Export(DirectoryInfo outDir, FileInfo? summary, ILogger logger)
	{
		string path = Path.Combine(outDir.FullName, $"{Language.EnglishUS.Code}.json");
		FlatLanguageFile existing = FlatLanguageFile.ReadFrom(path);
		logger.LogInformation("Loaded {Path}: {Count} keys", path, existing.Count);

		LocalizationManager defaults = LocalizationService.CreateDefaults();
		List<string> added = [];
		List<string> skipped = [];
		HashSet<string> codeKeys = [with(StringComparer.Ordinal)];
		foreach (KeyValuePair<string, LocalizedString> item in defaults.Strings)
		{
			codeKeys.Add(item.Key);
			if (existing.ContainsKey(item.Key))
			{
				continue;
			}
			if (!item.Value.TryGetValue(Language.EnglishUS, out string? text))
			{
				skipped.Add(item.Key);
				continue;
			}

			existing.Add(item.Key, text);
			added.Add(item.Key);
		}
		added.Sort(StringComparer.Ordinal);
		skipped.Sort(StringComparer.Ordinal);
		List<string> orphaned = existing.Keys.Where(x => !codeKeys.Contains(x)).ToList(); // already ordinal-sorted

		if (added.Count > 0)
		{
			existing.WriteTo(path);
			logger.LogInformation("Wrote {Path}: added {Count} keys", path, added.Count);
		}
		else
		{
			logger.LogDebug("No keys to add; {Path} left untouched", path);
		}

		string report = BuildReport(path, added, skipped, orphaned);
		Console.Write(report);
		if (summary is not null)
		{
			File.AppendAllText(summary.FullName, BuildMarkdown(path, added, skipped, orphaned), new UTF8Encoding(false));
		}

		return 0;
	}

	private static string BuildReport(string path, List<string> added, List<string> skipped, List<string> orphaned)
	{
		StringBuilder sb = new();
		sb.Append($"{path}: {(added.Count > 0 ? "updated" : "unchanged")}\n");
		sb.Append($"Added keys ({added.Count}):\n");
		foreach (string key in added)
		{
			sb.Append($"  {key}\n");
		}
		sb.Append($"Skipped (no en-US default) ({skipped.Count}):\n");
		foreach (string key in skipped)
		{
			sb.Append($"  {key}\n");
		}
		sb.Append($"Orphaned keys ({orphaned.Count}):\n");
		foreach (string key in orphaned)
		{
			sb.Append($"  {key}\n");
		}
		return sb.ToString();
	}

	private static string BuildMarkdown(string path, List<string> added, List<string> skipped, List<string> orphaned)
	{
		StringBuilder sb = new();
		sb.Append($"## Localization export: `{path}`\n\n");
		sb.Append($"### Added keys ({added.Count})\n\n");
		if (added.Count == 0)
		{
			sb.Append("None.\n");
		}
		foreach (string key in added)
		{
			sb.Append($"- `{key}`\n");
		}
		sb.Append($"\n### Skipped (no en-US default) ({skipped.Count})\n\n");
		if (skipped.Count == 0)
		{
			sb.Append("None.\n");
		}
		foreach (string key in skipped)
		{
			sb.Append($"- `{key}`\n");
		}
		sb.Append($"\n### Orphaned keys ({orphaned.Count})\n\n");
		sb.Append("In the file but no longer in code; not deleted.\n\n");
		if (orphaned.Count == 0)
		{
			sb.Append("None.\n");
		}
		foreach (string key in orphaned)
		{
			sb.Append($"- `{key}`\n");
		}
		sb.Append('\n');
		return sb.ToString();
	}
}
