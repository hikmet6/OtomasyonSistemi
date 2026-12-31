using System.Text.RegularExpressions;

namespace Otomasyon.ArchitectureTests;

/// <summary>
/// The Reporting module's boundary (issue 15, K9; ADR 0013): its views in the <c>reporting</c> schema are the one place
/// that reads other modules' tables, and nothing else leans on Reporting in return.
/// </summary>
public sealed partial class ReportingBoundaryTests
{
    private const string Reporting = "Otomasyon.Modules.Reporting";

    private const string ReportingContracts = "Otomasyon.Modules.Reporting.Contracts";

    private const string Api = "Otomasyon.Api";

    [Fact]
    public void Only_the_reporting_module_names_the_reporting_schema()
    {
        var reportingFolder = Path.Combine(SolutionLayout.RepoRoot, "src", "Modules", "Reporting", Reporting) + Path.DirectorySeparatorChar;
        var violations = Directory.EnumerateFiles(Path.Combine(SolutionLayout.RepoRoot, "src"), "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".razor", StringComparison.Ordinal) || path.EndsWith(".sql", StringComparison.Ordinal))
            .Where(path => !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => segment is "bin" or "obj"))
            .Where(path => !path.StartsWith(reportingFolder, StringComparison.OrdinalIgnoreCase))
            .Where(path => SchemaReference().IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(SolutionLayout.RepoRoot, path))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void No_project_but_the_host_references_the_reporting_module() =>
        Assert.Empty(SolutionLayout.SourceProjects
            .Where(project => project.Name != Api && project.ProjectReferences.Contains(Reporting))
            .Select(project => project.Name));

    [Fact]
    public void The_web_projects_see_only_the_reporting_contracts()
    {
        var web = SolutionLayout.SourceProjects.Where(project => SolutionLayout.IsWeb(project.Name)).ToList();

        Assert.DoesNotContain(web, project => project.ProjectReferences.Contains(Reporting));
        Assert.Contains(ReportingContracts, web.Single(project => project.Name == SolutionLayout.WebUi).ProjectReferences);
    }

    [Fact]
    public void The_reporting_module_reaches_other_modules_only_through_their_contracts()
    {
        var reporting = SolutionLayout.SourceProjects.Single(project => project.Name == Reporting);

        Assert.All(reporting.ProjectReferences, reference => Assert.True(
            reference == SolutionLayout.SharedKernel || reference == SolutionLayout.Infrastructure || SolutionLayout.IsContracts(reference),
            reference));
        Assert.Contains("Otomasyon.Modules.Inventory.Contracts", reporting.ProjectReferences);
    }

    /// <summary>
    /// ADR 0013's allow-list: the views read the Inventory tables, five catalog tables and each other, nothing else (no
    /// users, parties or locations; those names come through the contracts). Review 15, M-4. The unit factors came with the
    /// amount of a sale line (T2-11).
    /// </summary>
    [Fact]
    public void The_reporting_views_read_only_the_tables_ADR_0013_allows()
    {
        string[] catalog = ["Products", "Brands", "Categories", "Units", "ProductUnitLink"];
        var references = ReportingFiles(Path.Combine("Persistence", "Migrations"))
            .Where(path => !path.EndsWith(".Designer.cs", StringComparison.Ordinal) && !path.EndsWith("ModelSnapshot.cs", StringComparison.Ordinal))
            .SelectMany(path => TableReference().Matches(File.ReadAllText(path)).Select(match => (Schema: match.Groups["schema"].Value, Table: match.Groups["table"].Value)))
            .Distinct()
            .ToList();

        Assert.Contains(references, reference => reference.Schema == "inventory");
        var forbidden = references.Where(reference => reference.Schema switch
        {
            "inventory" or "reporting" => false,
            "catalog" => !catalog.Contains(reference.Table),
            _ => true,
        }).ToList();

        Assert.Empty(forbidden);
    }

    /// <summary>Outside its migrations the module reads only its views: no raw SQL on another module's schema.</summary>
    [Fact]
    public void The_reporting_code_names_no_other_schema_outside_its_migrations()
    {
        var migrations = Path.Combine("Persistence", "Migrations") + Path.DirectorySeparatorChar;
        var violations = ReportingFiles(string.Empty)
            .Where(path => !Path.GetRelativePath(ReportingFolder, path).StartsWith(migrations, StringComparison.Ordinal))
            .Where(path => OtherSchemaInCode().IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(SolutionLayout.RepoRoot, path))
            .ToList();

        Assert.Empty(violations);
    }

    /// <summary>
    /// No module but Reporting names another module's tables in its SQL, its migrations included: raw SQL would walk round
    /// the contracts (ADR 0001) without a project reference that gives it away.
    /// </summary>
    [Fact]
    public void Only_the_reporting_module_reads_another_modules_tables_in_SQL()
    {
        var violations = SolutionLayout.Modules
            .Where(module => module != "Reporting")
            .SelectMany(module =>
            {
                var files = Directory.EnumerateFiles(Path.Combine(SolutionLayout.RepoRoot, "src", "Modules", module), "*.*", SearchOption.AllDirectories)
                    .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".sql", StringComparison.Ordinal))
                    .Where(path => !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => segment is "bin" or "obj"))
                    .Select(path => (Path: path, Text: File.ReadAllText(path)))
                    .ToList();
                var own = files.Where(file => file.Path.EndsWith("DbContext.cs", StringComparison.Ordinal))
                    .SelectMany(file => SchemaConstant().Matches(file.Text).Select(match => match.Groups["schema"].Value))
                    .ToHashSet(StringComparer.Ordinal);
                Assert.NotEmpty(own);
                return files.SelectMany(file => SchemaInSql().Matches(file.Text)
                    .Where(match => !own.Contains(match.Groups["schema"].Value))
                    .Select(match => $"{Path.GetRelativePath(SolutionLayout.RepoRoot, file.Path)}: {match.Value}"));
            })
            .ToList();

        Assert.Empty(violations);
    }

    /// <summary>
    /// The schema list the scans above match is written by hand. A new module's schema (T2's sales, for one) would slip
    /// past them, so every <c>Schema</c> constant a module's DbContext declares must be on the list. Review 15 fix round, N-c.
    /// </summary>
    [Fact]
    public void Every_module_schema_is_on_the_scans_list()
    {
        var listed = ModuleSchemas.Split('|').Append("reporting").ToHashSet(StringComparer.Ordinal);
        var declared = Directory.EnumerateFiles(Path.Combine(SolutionLayout.RepoRoot, "src", "Modules"), "*DbContext.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => segment is "bin" or "obj"))
            .SelectMany(path => SchemaConstant().Matches(File.ReadAllText(path)).Select(match => match.Groups["schema"].Value))
            .ToList();

        Assert.Contains("inventory", declared);
        Assert.DoesNotContain(declared, schema => !listed.Contains(schema));
    }

    /// <summary>Every module schema other than Reporting's own, for the scans below; <see cref="Every_module_schema_is_on_the_scans_list"/> keeps it whole.</summary>
    private const string ModuleSchemas = "inventory|catalog|crm|identity|jobs|org|parties";

    private static string ReportingFolder => Path.Combine(SolutionLayout.RepoRoot, "src", "Modules", "Reporting", Reporting);

    private static IEnumerable<string> ReportingFiles(string folder) =>
        Directory.EnumerateFiles(Path.Combine(ReportingFolder, folder), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => segment is "bin" or "obj"));

    /// <summary>A table as the views' SQL names it, <c>[schema].[Table]</c> or <c>schema.Table</c>, for every module schema.</summary>
    [GeneratedRegex(@"\[?\b(?<schema>" + ModuleSchemas + @"|reporting|dbo)\]?\.\[?(?<table>[A-Za-z_]+)\]?")]
    private static partial Regex TableReference();

    /// <summary>
    /// Another module's schema in code: bracketed as SQL writes it, or as a C# literal (a <c>FromSqlRaw</c> or <c>ToTable</c>
    /// pointing past the views). A bare <c>catalog.</c> is a C# variable, so code is held to these two shapes.
    /// </summary>
    [GeneratedRegex(@"""(" + ModuleSchemas + @"|dbo)""|\[(" + ModuleSchemas + @"|dbo)\]")]
    private static partial Regex OtherSchemaInCode();

    /// <summary>
    /// A module's schema where SQL names a table: <c>[schema].</c>, or <c>schema.</c> after a keyword in capitals. A bare
    /// <c>catalog.</c> and an indexer <c>x[jobs].</c> are C#.
    /// </summary>
    [GeneratedRegex(@"(?<![\w\])])\[(?<schema>" + ModuleSchemas + @")\]\s*\.|\b(?:FROM|JOIN|UPDATE|INTO)\s+(?<schema>" + ModuleSchemas + @")\s*\.")]
    private static partial Regex SchemaInSql();

    /// <summary>The schema as SQL names it: <c>[reporting]</c>, <c>reporting.X</c> or the C# literal <c>"reporting"</c>.</summary>
    [GeneratedRegex(@"\[reporting\]|\breporting\.\[?[A-Za-z]|""reporting""")]
    private static partial Regex SchemaReference();

    /// <summary>A DbContext's schema constant: <c>public const string Schema = "x";</c>.</summary>
    [GeneratedRegex(@"const\s+string\s+Schema\s*=\s*""(?<schema>[a-z_]+)""")]
    private static partial Regex SchemaConstant();
}
