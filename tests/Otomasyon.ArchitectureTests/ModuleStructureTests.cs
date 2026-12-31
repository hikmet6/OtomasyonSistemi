namespace Otomasyon.ArchitectureTests;

public sealed class ModuleStructureTests
{
    public static TheoryData<string> Modules => new(SolutionLayout.Modules);

    /// <summary>The list is written by hand: a module's folder that is not on it would pass the rules below unseen.</summary>
    [Fact]
    public void Every_folder_of_modules_is_a_module_on_the_list() =>
        Assert.Equal(
            SolutionLayout.Modules.Order(StringComparer.Ordinal),
            Directory.EnumerateDirectories(Path.Combine(SolutionLayout.RepoRoot, "src", "Modules")).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(Modules))]
    public void Every_module_has_an_implementation_project(string module) =>
        Assert.Contains(SolutionLayout.SourceProjects, project => project.Name == $"Otomasyon.Modules.{module}");

    [Theory]
    [MemberData(nameof(Modules))]
    public void Every_module_has_a_contracts_project(string module) =>
        Assert.Contains(SolutionLayout.SourceProjects, project => project.Name == $"Otomasyon.Modules.{module}.Contracts");
}
