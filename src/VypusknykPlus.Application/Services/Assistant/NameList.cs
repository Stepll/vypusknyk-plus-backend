using System.Text;
using System.Text.RegularExpressions;

namespace VypusknykPlus.Application.Services.Assistant;

public record ClassNames(string ClassName, List<string> Names);

/// <param name="Suggestion">What to print instead, when it is clear.</param>
public record NameProblem(string ClassName, string? Name, string Problem, string? Suggestion = null);

public record NameCheck(int Total, List<ClassNames> Classes, List<NameProblem> Problems, int EmptyLinesRemoved);

/// <summary>Turns a list copied from Excel into names by class and finds what usually goes wrong in print.</summary>
public static partial class NameList
{
    /// <summary>Longer than any real full name with a patronymic: something else got into the line.</summary>
    public const int LongName = 45;
    private const int MaxLines = 5000;

    // Letters that look the same: a list typed with a wrong keyboard layout prints with uneven letters
    private const string Latin = "ABCEHIKMOPTXYaceikopxy";
    private const string Cyrillic = "АВСЕНІКМОРТХУасеікорху";

    private static readonly HashSet<string> Headers = new(StringComparer.OrdinalIgnoreCase)
    {
        "№", "№ з/п", "№ п/п", "n", "піб", "п.і.б.", "п.і.б", "прізвище", "ім'я", "по батькові", "прізвище та ім'я", "прізвище, ім'я",
        "прізвище ім'я", "прізвище, ім'я, по батькові", "прізвище ім'я по батькові", "ім'я та прізвище", "ім'я прізвище", "клас", "учень", "учні", "випускник", "випускники", "список",
    };

    /// <summary>One person per line. A class is a line of its own ("11-А") or a column.</summary>
    public static NameCheck Parse(string? text, int maxPerClass, int maxClasses)
    {
        var classes = new List<ClassNames>();
        var (current, empty) = ("", 0);
        var lines = (text ?? "").ReplaceLineEndings("\n").Trim('\n').Split('\n');
        if (lines.Length > MaxLines) throw new ArgumentException($"Завеликий список: більше {MaxLines} рядків");

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) { empty++; continue; }
            foreach (var row in Rows(line))
            {
                string? className = null;
                var words = new List<string>();
                foreach (var cell in row.Select(Clean).Where(c => c.Length > 0))
                {
                    if (AsClass(cell) is { } found) className ??= found;
                    else if (!Number().IsMatch(cell) && !Headers.Contains(cell)) words.Add(cell);
                }
                if (words.Count == 0) current = className ?? current;
                else Add(classes, className ?? current, string.Join(' ', words));
            }
        }
        return Check(classes, maxPerClass, maxClasses, empty);
    }

    /// <summary>Checks names already split into classes. Look-alike letters are replaced, everything else is only reported.</summary>
    public static NameCheck Check(IEnumerable<ClassNames> source, int maxPerClass, int maxClasses, int emptyLines = 0)
    {
        var classes = new List<ClassNames>();
        var problems = new List<NameProblem>();
        foreach (var group in source)
        {
            var className = Clean(group.ClassName);
            className = AsClass(className) ?? className;
            foreach (var raw in (group.Names ?? []).SelectMany(n => (n ?? "").ReplaceLineEndings("\n").Split('\n')))
            {
                var name = Clean(raw);
                if (name.Length == 0) { emptyLines++; continue; }
                var printed = ToCyrillic(name);
                if (printed != name) problems.Add(new(className, name, "Латинські літери серед українських, замінено на схожі українські", printed));
                Add(classes, className, printed);
            }
        }

        foreach (var (className, names) in classes)
        {
            foreach (var name in names) problems.AddRange(Problems(className, name));
            problems.AddRange(names.GroupBy(Key).Where(g => g.Count() > 1)
                .Select(g => new NameProblem(className, g.First(), $"Повторюється {g.Count()} рази. Це повні тезки чи помилка?")));
            if (names.Count > maxPerClass) problems.Add(new(className, null, $"У класі {names.Count} імен, можна до {maxPerClass}"));
        }
        problems.AddRange(classes.SelectMany(c => c.Names.Select(n => (Key: Key(n), Name: n, c.ClassName)).DistinctBy(n => n.Key))
            .GroupBy(n => n.Key).Where(g => g.Count() > 1)
            .Select(g => new NameProblem(string.Join(", ", g.Select(n => n.ClassName)), g.First().Name, "Те саме ім'я в кількох класах")));
        if (classes.Count > maxClasses) problems.Add(new("", null, $"Класів {classes.Count}, в одному замовленні можна до {maxClasses}"));

        return new(classes.Sum(c => c.Names.Count), classes, problems, emptyLines);
    }

    private static IEnumerable<NameProblem> Problems(string className, string name)
    {
        var (latin, cyrillic) = (AnyLatin().IsMatch(name), AnyCyrillic().IsMatch(name));
        if (latin && cyrillic) yield return new(className, name, "Латинські літери серед українських");
        else if (latin) yield return new(className, name, "Ім'я латиницею. Так і друкувати?");
        if (OnlyRussian().IsMatch(name)) yield return new(className, name, "Є літери, яких немає в українській абетці");
        if (Strange().IsMatch(name)) yield return new(className, name, "Є цифри або зайві символи");
        if (name.Length > LongName) yield return new(className, name, $"Задовге: {name.Length} символів. Можливо, в рядок потрапило зайве");
        if (!name.Contains(' ')) yield return new(className, name, "Лише одне слово: немає імені або прізвища?");
        else if (char.IsLower(name[0]) || name == name.ToUpperInvariant() && name.Length > 6) yield return new(className, name, "Перевірте великі й малі літери");
    }

    private static void Add(List<ClassNames> classes, string className, string name)
    {
        var group = classes.Find(c => c.ClassName == className);
        if (group is null) classes.Add(group = new(className, []));
        group.Names.Add(name);
    }

    /// <summary>
    /// Cells of the line. Tabs and semicolons always separate columns. A comma separates either columns
    /// ("Коваль,Олена") or people ("Коваль Олена, Бондар Іван").
    /// </summary>
    private static IEnumerable<string[]> Rows(string line)
    {
        var cells = line.Split('\t', ';', '|');
        if (cells.Length > 1 || !line.Contains(',')) return [cells];
        var parts = line.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 && parts.All(p => p.Contains(' ') && AsClass(p) is null) && !Headers.Contains(Clean(line)) ? parts.Select(p => new[] { p }) : [parts];
    }

    private static string Clean(string? text)
    {
        text = Invisible().Replace((text ?? "").Normalize(NormalizationForm.FormC), "");
        text = Apostrophes().Replace(text, "'").Trim(' ', '\u00A0', '\t', '"', ',', '.', ':').Trim();
        text = ListNumber().Replace(text, "");
        return Spaces().Replace(text, " ").Trim();
    }

    /// <summary>"11 а клас" → "11-А"; null when it is not a class.</summary>
    private static string? AsClass(string text)
    {
        var match = SchoolClass().Match(ToCyrillic(text, always: true));
        return match.Success ? $"{match.Groups[1].Value}-{match.Groups[2].Value.ToUpperInvariant()}" : null;
    }

    private static string ToCyrillic(string text, bool always = false) =>
        !always && !AnyCyrillic().IsMatch(text) ? text
            : MixedWord().Replace(text, word => always || AnyCyrillic().IsMatch(word.Value)
                ? string.Concat(word.Value.Select(c => Latin.IndexOf(c) is var i and >= 0 ? Cyrillic[i] : c)) : word.Value);

    private static string Key(string name) => name.ToLowerInvariant();

    [GeneratedRegex(@"^(?:клас\s*:?\s*)?(1[0-2]|[1-9])\s*[-–—]?\s*[""«(]?\s*([а-яіїєґ])\s*[""»)]?(?:\s*клас)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SchoolClass();
    [GeneratedRegex(@"^\d+[.)]?$")] private static partial Regex Number();
    [GeneratedRegex(@"^\d+\s*[.)]\s*(?=\p{L})")] private static partial Regex ListNumber();
    [GeneratedRegex("[’‘ʼ`´′]")] private static partial Regex Apostrophes();
    [GeneratedRegex("[\u200B-\u200F\u202A-\u202E\u2060\uFEFF\u00AD]")] private static partial Regex Invisible();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"[\p{L}']+")] private static partial Regex MixedWord();
    [GeneratedRegex(@"\p{IsCyrillic}")] private static partial Regex AnyCyrillic();
    [GeneratedRegex("[A-Za-z]")] private static partial Regex AnyLatin();
    [GeneratedRegex("[ыэъёЫЭЪЁ]")] private static partial Regex OnlyRussian();
    [GeneratedRegex(@"[^\p{L}\p{M}' .\-–()]")] private static partial Regex Strange();
}
