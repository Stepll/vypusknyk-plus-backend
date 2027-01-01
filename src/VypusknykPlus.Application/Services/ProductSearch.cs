using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

/// <summary>
/// Finds products by the words a customer typed. Endings do not matter («вчителю» finds «вчитель»), nor do apostrophes,
/// Russian letters and a few Russian words
/// </summary>
public class ProductSearch
{
    /// <summary>Where all the words were found, from the best place to the worst</summary>
    public enum Match { Name, NameStem, Details, Description }

    public const int MaxLength = 100;
    private const int MaxWords = 8;
    private const string Vowels = "аеіоуюяйь";

    // Words that say nothing about a product, unless there are no others
    private static readonly HashSet<string> Weak = [.. new[] { "для", "на", "від", "до", "та", "із", "зі", "за", "по", "або", "чи", "из", "от", "или", "школа", "школи", "школу" }.Select(Plain)];

    // They tell about the use of a product: almost every ribbon is for «Останній дзвоник»
    private static readonly string[] UseAttributes = ["Подія", "Для кого", "Догляд", "Країна виробництва", "Мова напису"];

    // What people call it → how the shop calls it. The beginning of a word is enough
    private static readonly (string Said, string Written)[] Synonyms =
        [.. new[] { ("лент", "стрічк"), ("первокла", "першокла"), ("колокол", "дзвон"), ("дзвіно", "дзвон"), ("садоч", "садк"), ("садик", "садк"), ("флаг", "прапор"), ("бейдж", "знач"), ("руковод", "керівник") }
            .Select(s => (Plain(s.Item1), Plain(s.Item2)))];

    private readonly List<(string Whole, string[] Stems)> _words = [];

    public ProductSearch(string? text)
    {
        text = text is { Length: > MaxLength } ? text[..MaxLength] : text;
        var words = Plain(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 1 || char.IsDigit(w[0])).ToList();
        // The shop has no «1 клас» and «4 клас» in the names
        for (var i = 0; i < words.Count - 1; i++)
        {
            if (words[i] is not ("1" or "4") || !words[i + 1].StartsWith("клас")) continue;
            words[i] = Plain(words[i] == "1" ? "першокласник" : "початкова");
            words.RemoveAt(i + 1);
        }
        if (!words.All(Weak.Contains)) words.RemoveAll(Weak.Contains);
        foreach (var word in words.Take(MaxWords))
        {
            // «9» must not find the width «9,6 см» or «шаблон №9»
            string[] stems = char.IsDigit(word[^1]) ? [$" {word} "] : [$" {Stem(word)}", .. Synonyms.Where(s => word.StartsWith(s.Said)).Select(s => $" {s.Written}")];
            _words.Add(($" {word} ", stems));
        }
    }

    /// <summary>Nothing to look for: an empty text or only signs</summary>
    public bool IsEmpty => _words.Count == 0;

    /// <summary>null when some of the words are nowhere in the product</summary>
    public Match? Find(string name, string? sku, IEnumerable<string?> details, string description)
    {
        var text = Spaced(name) + Spaced(sku);
        if (_words.All(w => text.Contains(w.Whole, StringComparison.Ordinal))) return Match.Name;
        if (HasAll(text)) return Match.NameStem;
        text += string.Concat(details.Select(Spaced));
        if (HasAll(text)) return Match.Details;
        return HasAll(text + Spaced(description)) ? Match.Description : null;
    }

    /// <summary>
    /// What is found and how well, null when nothing is looked for. What only mentions the words in the description is left out if there is something better.
    /// A few hundred products are read whole: the database cannot compare words without endings
    /// </summary>
    public static async Task<Dictionary<long, Match>?> FindAsync(IQueryable<Product> products, string? text)
    {
        var search = new ProductSearch(text);
        if (search.IsEmpty) return null;
        var all = await products.Select(p => new { p.Id, p.Name, p.Sku, p.Description, p.Attributes, p.Tags, Category = p.Category.Name, Subcategory = p.Subcategory!.Name }).ToListAsync();
        var found = new Dictionary<long, Match>();
        foreach (var p in all)
        {
            var use = p.Attributes.Where(a => UseAttributes.Contains(a.Name)).ToList();
            var match = search.Find(p.Name, p.Sku, [p.Category, p.Subcategory, .. p.Tags, .. p.Attributes.Except(use).Select(a => a.Value)],
                string.Join(' ', use.Select(a => a.Value).Append(p.Description)));
            if (match is not null) found[p.Id] = match.Value;
        }
        return found.Values.Any(m => m != Match.Description) ? found.Where(f => f.Value != Match.Description).ToDictionary() : found;
    }

    private bool HasAll(string text) => _words.All(w => w.Stems.Any(s => text.Contains(s, StringComparison.Ordinal)));

    private static string Spaced(string? text) => $" {Plain(text)} ";

    /// <summary>Without the ending, which changes from «стрічка» to «стрічок»</summary>
    private static string Stem(string word)
    {
        if (word.Length >= 6 || word.Length == 5 && word.EndsWith("ок")) return word[..^2]; // «садок» is «садка»
        var end = word.Length;
        while (end > 3 && word.Length - end < 2 && Vowels.Contains(word[end - 1])) end--;
        return word[..end];
    }

    /// <summary>Words separated by spaces, with letters that are often confused made the same</summary>
    private static string Plain(string? text)
    {
        // Text copied on a Mac may hold "ї" as two characters
        var source = (text ?? "").Normalize(NormalizationForm.FormC).ToLower(CultureInfo.InvariantCulture);
        var result = new StringBuilder(source.Length);
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            var last = result.Length > 0 ? result[^1] : ' ';
            if (char.IsDigit(c))
            {
                if (char.IsLetter(last)) result.Append(' ');
                if (i > 0 && source[i - 1] == '№') result.Append('№');
                result.Append(c);
            }
            else if (char.IsLetter(c))
            {
                c = c switch { 'и' or 'ї' or 'ы' => 'і', 'є' or 'э' or 'ё' => 'е', 'ґ' => 'г', 'ъ' => 'ь', _ => c };
                // «учитель» and «вчитель» are the same word
                if (c == 'в' && last is ' ' && i + 1 < source.Length && "бвгґджзклмнпрстфхцчшщ".Contains(source[i + 1])) c = 'у';
                if (char.IsDigit(last) && last != ' ') result.Append(' ');
                if (c != last) result.Append(c); // «классный» is «класний»
            }
            else if (c is ',' or '.' && char.IsDigit(last) && i + 1 < source.Length && char.IsDigit(source[i + 1])) result.Append('.');
            else if (!"'’‘ʼ`´′".Contains(c) && last != ' ') result.Append(' ');
        }
        return result.ToString().TrimEnd();
    }
}
