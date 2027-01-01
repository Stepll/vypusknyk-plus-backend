using VypusknykPlus.Application.Services;
using Xunit;
using Match = VypusknykPlus.Application.Services.ProductSearch.Match;

namespace VypusknykPlus.Tests.Services;

public class ProductSearchTests
{
    private static Match? Find(string text, string name, string description = "", string? sku = null, params string?[] details) =>
        new ProductSearch(text).Find(name, sku, details, description);

    [Theory]
    [InlineData("завуч", "Стрічка «Завуч» синя атласна", Match.Name)]
    [InlineData("  СТРІЧКА   завуч ", "Стрічка «Завуч» синя атласна", Match.Name)]
    [InlineData("стрічка для завуча", "Стрічка «Завуч» синя атласна", Match.NameStem)]
    [InlineData("учителю", "Стрічка «Перший вчитель»", Match.NameStem)]
    [InlineData("дитячий садок", "Стрічка «Випускник дитячого садка»", Match.NameStem)]
    [InlineData("директор школи", "Стрічка «Директор» синя", Match.Name)]
    [InlineData("бутоньерки", "Бутоньєрка бордова", Match.NameStem)]
    [InlineData("дерев\u0027яна ручка", "Дзвоник із дерев’яною ручкою", Match.NameStem)]
    [InlineData("лента выпускник", "Стрічка «Випускник 2027»", Match.NameStem)]
    [InlineData("первоклассница", "Стрічка «Першокласниця»", Match.NameStem)]
    [InlineData("классный руководитель", "Стрічка «Класний керівник»", Match.NameStem)]
    [InlineData("4 клас", "Стрічка «Випускник початкової школи»", Match.NameStem)]
    [InlineData("1-Б клас", "Значок «Першокласник»", Match.Name)]
    [InlineData("випускник 9 класу", "Стрічка «Випускник 9-го класу»", Match.Name)]
    [InlineData("3д", "Стрічка синя, 3Д напис", Match.Name)]
    [InlineData("№4", "Стрічка, шаблон №4 (корона)", Match.Name)]
    public void FindsInTheName(string text, string name, Match expected) => Assert.Equal(expected, Find(text, name));

    [Theory]
    [InlineData("завуч", "Стрічка «Директор»")]
    [InlineData("червона стрічка", "Стрічка синя")]
    [InlineData("9", "Стрічка 9,6 см")]
    [InlineData("9", "Стрічка, шаблон №9")]
    [InlineData("1", "Дзвоник, 11 штук")]
    public void EveryWordIsNeeded(string text, string name) => Assert.Null(Find(text, name));

    [Fact]
    public void LooksFurtherThanTheName()
    {
        Assert.Equal(Match.Details, Find("стрічка кубок", "Стрічка «Відмінник»", "Опис із кубком", null, null, "Кубок"));
        Assert.Equal(Match.Description, Find("стрічка козак", "Стрічка синя", "Поруч козак"));
        Assert.Equal(Match.Name, Find("ab-12", "Стрічка синя", "", "AB-12"));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("  ", true)]
    [InlineData("!!! «»", true)]
    [InlineData("а", true)]
    [InlineData("для", false)]
    [InlineData("9", false)]
    public void KnowsWhenThereIsNothingToLookFor(string? text, bool expected) => Assert.Equal(expected, new ProductSearch(text).IsEmpty);

    [Fact]
    public void LongTextIsCut() => Assert.Equal(Match.Name, Find("синя " + new string('я', 300) + string.Concat(Enumerable.Repeat(" слово", 5000)), "Синя я"));
}
