using MCModMigrator.Core.Mods;
using Xunit;

namespace MCModMigrator.Core.Tests;

public class TomlLiteTests
{
    private const string Sample = """
        modLoader="javafml"
        loaderVersion="[47,)"
        license="MIT"

        [[mods]]
        modId="example"
        version="1.0.0"
        displayName="Example Mod"
        description='''
        第一行描述
        第二行 = 有等号 # 有井号
        '''
        logoFile="example.png"

        [[mods]]
        modId="second"
        displayName="Second"

        [[dependencies.example]]
            modId="forge"
            mandatory=true
            versionRange="[47,)"
        """;

    [Fact]
    public void 读顶层键值()
    {
        var document = TomlLiteDocument.Parse(Sample);

        Assert.Equal("javafml", TomlLiteDocument.GetValue(document.Root, "modLoader"));
        Assert.Equal("[47,)", TomlLiteDocument.GetValue(document.Root, "loaderVersion"));
    }

    [Fact]
    public void 读数组表的多个条目()
    {
        var document = TomlLiteDocument.Parse(Sample);
        var mods = document.GetArrayTables("mods");

        Assert.Equal(2, mods.Count);
        Assert.Equal("example", TomlLiteDocument.GetValue(mods[0], "modId"));
        Assert.Equal("Example Mod", TomlLiteDocument.GetValue(mods[0], "displayName"));
        Assert.Equal("second", TomlLiteDocument.GetValue(mods[1], "modId"));
    }

    [Fact]
    public void 多行字符串不会破坏后续键解析()
    {
        var document = TomlLiteDocument.Parse(Sample);
        var mods = document.GetArrayTables("mods");

        var description = TomlLiteDocument.GetValue(mods[0], "description");
        Assert.NotNull(description);
        Assert.Contains("第一行描述", description);
        Assert.Contains("第二行", description);

        // description 之后还有 logoFile，必须仍然读得到
        Assert.Equal("example.png", TomlLiteDocument.GetValue(mods[0], "logoFile"));
    }

    [Fact]
    public void 按前缀读依赖表()
    {
        var document = TomlLiteDocument.Parse(Sample);
        var dependencies = document.GetArrayTablesByPrefix("dependencies.");

        var dependency = Assert.Single(dependencies);
        Assert.Equal("dependencies.example", dependency.Path);
        Assert.Equal("forge", TomlLiteDocument.GetValue(dependency.Values, "modId"));
        Assert.Equal("true", TomlLiteDocument.GetValue(dependency.Values, "mandatory"));
    }

    [Fact]
    public void 注释与空行被忽略()
    {
        var document = TomlLiteDocument.Parse("""
            # 注释
            modLoader = "lowcodefml"

            # 又一行注释
            """);

        Assert.Equal("lowcodefml", TomlLiteDocument.GetValue(document.Root, "modLoader"));
    }
}
