using VypusknykPlus.Application.Services.Assistant;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class NameListTests
{
    private static NameCheck Parse(string text) => NameList.Parse(text, 40, 20);
    private static string Flat(NameCheck c) => string.Join(" | ", c.Classes.Select(g => $"{g.ClassName}: {string.Join(", ", g.Names)}"));

    [Theory]
    // a class as a line of its own, numbering, empty lines
    [InlineData("11-А\n1. Коваль Олена\n2) Бондар Іван\n\n11 б клас\nШевчук Марія", "11-А: Коваль Олена, Бондар Іван | 11-Б: Шевчук Марія")]
    // Excel: number, surname, name, class; with a header
    [InlineData("№\tПрізвище\tІм'я\tКлас\n1\tКоваль\tОлена\t11-А\n2\tБондар\tІван\t11-Б\n3\tШевчук\tМарія\t11-А", "11-А: Коваль Олена, Шевчук Марія | 11-Б: Бондар Іван")]
    // the class is only in the first row of its block
    [InlineData("11-А;Коваль Олена\n;Бондар Іван", "11-А: Коваль Олена | : Бондар Іван")]
    // commas between columns and between people
    [InlineData("Коваль,Олена\nБондар,Іван", ": Коваль Олена, Бондар Іван")]
    [InlineData("Коваль Олена, Бондар Іван", ": Коваль Олена, Бондар Іван")]
    // a class typed with Latin letters is the same class
    [InlineData("11-A\nКоваль Олена\n11-А\nБондар Іван", "11-А: Коваль Олена, Бондар Іван")]
    [InlineData("Список\r\n  Коваль   Олена \r\n\u200BБондар Дем’ян", ": Коваль Олена, Бондар Дем'ян")]
    [InlineData("", "")]
    public void List_IsSplitIntoClasses(string text, string expected) => Assert.Equal(expected, Flat(Parse(text)));

    [Fact]
    public void LookAlikeLetters_AreReplacedAndReported()
    {
        var check = Parse("Кoваль Oлена"); // Latin o and O
        Assert.Equal("Коваль Олена", check.Classes[0].Names[0]);
        Assert.Equal(("Кoваль Oлена", "Коваль Олена"), (check.Problems.Single().Name, check.Problems.Single().Suggestion));
    }

    [Theory]
    [InlineData("Коваль Олеnа", "Латинські")]
    [InlineData("Smith Anna", "латиницею")]
    [InlineData("Коваль Олена 2009", "цифри")]
    [InlineData("Рыбак Олена", "українській абетці")]
    [InlineData("Коваль", "одне слово")]
    [InlineData("КОВАЛЬ ОЛЕНА", "великі й малі")]
    [InlineData("коваль олена", "великі й малі")]
    [InlineData("Коваль Олена Петрівна переведена з іншої школи у вересні", "Задовге")]
    [InlineData("Коваль Олена\nКОваль олена", "Повторюється")]
    [InlineData("11-А\nКоваль Олена\n11-Б\nКоваль Олена", "кількох класах")]
    public void Mistakes_AreReported(string text, string problem) => Assert.Contains(Parse(text).Problems, p => p.Problem.Contains(problem));

    [Theory]
    [InlineData("Нечуй-Левицький Дем'ян Петрович")]
    [InlineData("Коваль О.І.")]
    [InlineData("Ґудзь Їжак")]
    public void GoodNames_HaveNoRemarks(string name)
    {
        var check = Parse(name);
        Assert.Empty(check.Problems);
        Assert.Equal(1, check.Total);
    }

    [Fact]
    public void Limits_AreReported()
    {
        var names = string.Join('\n', Enumerable.Range(0, 5).Select(n => $"Коваль Олена{(char)('а' + n)}"));
        Assert.Contains(NameList.Parse(names, 4, 20).Problems, p => p.Name is null && p.Problem.Contains("5"));
        Assert.Contains(NameList.Parse("11-А\nКоваль Олена\n11-Б\nБондар Іван", 40, 1).Problems, p => p.Problem.Contains("Класів 2"));
        Assert.Throws<ArgumentException>(() => Parse(string.Concat(Enumerable.Repeat("а б\n", 5002))));
    }
}
