namespace Otomasyon.ArchitectureTests;

/// <summary>
/// Module boundaries (ADR 0001): modules reach each other only through their *.Contracts
/// projects, and the WebAssembly client never pulls in server-side code.
/// </summary>
public sealed class DependencyRuleTests
{
    [Fact]
    public void Shared_kernel_references_no_other_project() =>
        Assert.Empty(Violations(
            project => project.Name == SolutionLayout.SharedKernel,
            isAllowed: _ => false));

    [Fact]
    public void Infrastructure_references_only_the_shared_kernel() =>
        Assert.Empty(Violations(
            project => project.Name == SolutionLayout.Infrastructure,
            isAllowed: reference => reference == SolutionLayout.SharedKernel));

    [Fact]
    public void Contracts_reference_only_the_shared_kernel() =>
        Assert.Empty(Violations(
            project => SolutionLayout.IsContracts(project.Name),
            isAllowed: reference => reference == SolutionLayout.SharedKernel));

    [Fact]
    public void Modules_reach_other_modules_only_through_contracts() =>
        Assert.Empty(Violations(
            project => SolutionLayout.IsModuleImplementation(project.Name),
            isAllowed: reference => reference == SolutionLayout.SharedKernel
                || reference == SolutionLayout.Infrastructure
                || SolutionLayout.IsContracts(reference)));

    [Fact]
    public void Web_projects_reference_only_contracts_the_shared_kernel_and_web_ui() =>
        Assert.Empty(Violations(
            project => SolutionLayout.IsWeb(project.Name),
            isAllowed: reference => reference == SolutionLayout.SharedKernel
                || reference == SolutionLayout.WebUi
                || SolutionLayout.IsContracts(reference)));

    [Fact]
    public void Contracts_and_web_projects_use_no_server_side_data_packages()
    {
        string[] serverOnlyPrefixes =
            // QRCoder too: labels are drawn on the server, so the WebAssembly bundle stays small.
            ["Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore.Identity", "Microsoft.Data.SqlClient", "QRCoder"];

        var violations = SolutionLayout.SourceProjects
            .Where(project => SolutionLayout.IsContracts(project.Name) || SolutionLayout.IsWeb(project.Name))
            .SelectMany(project => project.PackageReferences
                .Where(package => serverOnlyPrefixes.Any(prefix => package.StartsWith(prefix, StringComparison.Ordinal)))
                .Select(package => $"{project.Name} -> {package}"))
            .ToList();

        Assert.Empty(violations);
    }

    private static List<string> Violations(Func<ProjectFile, bool> appliesTo, Func<string, bool> isAllowed) =>
        SolutionLayout.SourceProjects
            .Where(appliesTo)
            .SelectMany(project => project.ProjectReferences
                .Where(reference => !isAllowed(reference))
                .Select(reference => $"{project.Name} -> {reference}"))
            .ToList();
}
