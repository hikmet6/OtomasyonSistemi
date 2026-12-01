namespace Otomasyon.ArchitectureTests;

public sealed class ModuleStructureTests
{
    public static TheoryData<string> Modules => new(SolutionLayout.Modules);

    [Theory]
    [MemberData(nameof(Modules))]
    public void Every_module_has_an_implementation_project(string module) =>
        Assert.Contains(SolutionLayout.SourceProjects, project => project.Name == $"Otomasyon.Modules.{module}");

    [Theory]
    [MemberData(nameof(Modules))]
    public void Every_module_has_a_contracts_project(string module) =>
        Assert.Contains(SolutionLayout.SourceProjects, project => project.Name == $"Otomasyon.Modules.{module}.Contracts");
}
