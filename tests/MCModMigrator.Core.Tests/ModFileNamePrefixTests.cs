using MCModMigrator.Core.Mods;
using Xunit;

namespace MCModMigrator.Core.Tests;

/// <summary>
/// 中文名前缀复用：国内整合包常把 jar 改成 <c>[钠] sodium-xxx.jar</c>，迁移后新文件名也要带这个前缀。
/// </summary>
public class ModFileNamePrefixTests
{
    [Theory]
    [InlineData("[钠] sodium-fabric-mc26.2-0.9.1.jar", "[钠] ")]
    [InlineData("[玉 🔍] Jade-mc26.2-Fabric-26.2.10.jar", "[玉 🔍] ")]
    [InlineData("[钠 · 扩展] sodium-extra-0.9.3+mc26.2.jar", "[钠 · 扩展] ")]
    [InlineData("[苹果皮] appleskin-fabric-mc26.2-3.0.10.jar", "[苹果皮] ")]
    [InlineData("[A][B] x.jar", "[A][B] ")]
    [InlineData("sodium-fabric-mc26.2-0.9.1.jar", "")]
    [InlineData("", "")]
    public void 取出开头的中文名方括号前缀(string fileName, string expected)
        => Assert.Equal(expected, ModFileNamePrefix.Extract(fileName));

    [Theory]
    [InlineData("[钠] sodium-fabric-mc26.2-0.9.1.jar", "sodium-fabric-mc26.3-0.9.4.jar", "[钠] sodium-fabric-mc26.3-0.9.4.jar")]
    [InlineData("sodium-fabric-mc26.2-0.9.1.jar", "sodium-fabric-mc26.3-0.9.4.jar", "sodium-fabric-mc26.3-0.9.4.jar")]
    [InlineData("[钠] old.jar", "[钠] new.jar", "[钠] new.jar")]
    public void 前缀只加一次(string sourceFileName, string targetFileName, string expected)
        => Assert.Equal(expected, ModFileNamePrefix.Combine(sourceFileName, targetFileName));
}
