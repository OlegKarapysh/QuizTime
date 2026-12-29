namespace QuizBank.Tests;

public sealed class ReferenceTests : IDisposable
{
    private readonly TestRepo _repo = new();

    public void Dispose() => _repo.Dispose();

    // Questions: references

    [Fact]
    public void Unknown_node_is_reported()
    {
        _repo.Replace(TestRepo.QuestionPath, "node: csharp", "node: missing");

        _repo.AssertError(TestRepo.QuestionPath, "node: missing", "Node 'missing' is not in roadmaps/sample.yaml.");
    }

    [Fact]
    public void Unknown_roadmap_is_reported()
    {
        _repo.Replace(TestRepo.QuestionPath, "roadmap: sample", "roadmap: other");

        _repo.AssertError(TestRepo.QuestionPath, "roadmap: other", "Roadmap 'other' does not exist in roadmaps/.");
    }

    [Fact]
    public void Unknown_concept_is_reported()
    {
        _repo.Replace(TestRepo.QuestionPath, "concept: operator-binding-static", "concept: missing");

        _repo.AssertError(TestRepo.QuestionPath, "concept: missing", "Concept 'missing' is not in the concept registry.");
    }

    [Fact]
    public void Area_must_match_the_concept()
    {
        _repo.Replace(TestRepo.QuestionPath, "area: C# language features", "area: Security");

        _repo.AssertError(TestRepo.QuestionPath, "area: Security",
            "Area 'Security' differs from the area of concept 'operator-binding-static' ('C# language features').");
    }

    [Fact]
    public void Tools_devops_and_cloud_is_an_area()
    {
        _repo.Replace(TestRepo.RoadmapPath, "areas: [C# language features]", "areas: [\"Tools, DevOps & cloud\"]");
        _repo.Replace(TestRepo.ConceptsPath, "area: C# language features", "area: Tools, DevOps & cloud");
        _repo.Replace(TestRepo.QuestionPath, "area: C# language features", "area: Tools, DevOps & cloud");

        Assert.Empty(_repo.Validate().Errors);
    }

    [Fact]
    public void Node_must_be_listed_on_the_concept()
    {
        _repo.Replace(TestRepo.QuestionPath, "id: csharp-001", "id: linq-001");
        _repo.Replace(TestRepo.QuestionPath, "node: csharp", "node: linq");
        _repo.Replace(TestRepo.QuestionPath, "check: checks/csharp-001/check.cs", "check: checks/linq-001/check.cs");
        _repo.Move(TestRepo.QuestionPath, "questions/sample/linq/linq-001.yaml");
        _repo.Move(TestRepo.CheckPath, "checks/linq-001/check.cs");

        _repo.AssertError("questions/sample/linq/linq-001.yaml", "node: linq",
            "Concept 'operator-binding-static' does not list node 'linq'; add it to the concept in concepts/sample.yaml.");
    }

    // Questions: ids and paths

    [Fact]
    public void File_path_must_match_roadmap_node_and_id()
    {
        _repo.Move(TestRepo.QuestionPath, "questions/sample/linq/csharp-001.yaml");

        _repo.AssertError("questions/sample/linq/csharp-001.yaml", "id: csharp-001",
            "File must be at questions/sample/csharp/csharp-001.yaml to match its roadmap, node and id.");
    }

    [Fact]
    public void Id_must_start_with_the_node()
    {
        _repo.Replace(TestRepo.QuestionPath, "id: csharp-001", "id: linq-001");
        _repo.Move(TestRepo.QuestionPath, "questions/sample/csharp/linq-001.yaml");

        _repo.AssertError("questions/sample/csharp/linq-001.yaml", "id: linq-001", "Id must be 'csharp-NNN' to match its node.");
    }

    [Fact]
    public void Id_needs_a_three_digit_sequence()
    {
        _repo.Replace(TestRepo.QuestionPath, "id: csharp-001", "id: csharp-1");

        _repo.AssertError(TestRepo.QuestionPath, "id: csharp-1", "/id: Value does not match the pattern");
    }

    [Fact]
    public void Duplicate_question_ids_are_reported()
    {
        _repo.Write("questions/sample/linq/csharp-001.yaml", File.ReadAllText(Path.Combine(_repo.Root, TestRepo.QuestionPath)));

        var report = _repo.Validate();

        Assert.Contains(report.Errors, e => e.Message == $"Duplicate question id 'csharp-001' (also in {TestRepo.QuestionPath}).");
    }

    [Fact]
    public void Yml_extension_is_rejected()
    {
        _repo.Move(TestRepo.QuestionPath, "questions/sample/csharp/csharp-001.yml");

        _repo.AssertError("questions/sample/csharp/csharp-001.yml", null, "Use the .yaml extension.");
    }

    // Concepts

    [Fact]
    public void Concept_area_is_checked_through_the_shared_schema()
    {
        _repo.Replace(TestRepo.ConceptsPath, "area: C# language features", "area: Testing");

        _repo.AssertError(TestRepo.ConceptsPath, "area: Testing", "/0/area: Value \"Testing\" is not one of");
    }

    [Fact]
    public void Concept_nodes_must_exist()
    {
        _repo.Replace(TestRepo.ConceptsPath, "nodes: [csharp]", "nodes: [csharp, missing]");

        _repo.AssertError(TestRepo.ConceptsPath, "nodes:", "Node 'missing' is not in any roadmap.");
    }

    [Fact]
    public void Duplicate_concept_ids_are_reported()
    {
        _repo.Write("concepts/sample2.yaml", File.ReadAllText(Path.Combine(_repo.Root, TestRepo.ConceptsPath)));

        _repo.AssertError("concepts/sample2.yaml", "- id:", "Duplicate concept id 'operator-binding-static' (also in concepts/sample.yaml).");
    }

    // Roadmaps

    [Fact]
    public void Roadmap_id_must_match_the_file_name()
    {
        _repo.Replace(TestRepo.RoadmapPath, "id: sample", "id: other");

        _repo.AssertError(TestRepo.RoadmapPath, "id: other", "Roadmap id 'other' must match the file name 'sample'.");
    }

    [Fact]
    public void Duplicate_node_ids_are_reported()
    {
        _repo.Replace(TestRepo.RoadmapPath, "- id: linq", "- id: csharp");

        _repo.AssertError(TestRepo.RoadmapPath, "title: LINQ", "Duplicate node id 'csharp'.", lineOffset: -1);
    }

    [Fact]
    public void Parent_must_exist()
    {
        _repo.Replace(TestRepo.RoadmapPath, "title: LINQ\n    parent: language", "title: LINQ\n    parent: missing");

        _repo.AssertError(TestRepo.RoadmapPath, "parent: missing", "Parent 'missing' is not a node in this roadmap.");
    }

    [Fact]
    public void Parent_loops_are_reported()
    {
        _repo.Replace(TestRepo.RoadmapPath, "title: Language", "title: Language\n    parent: csharp");

        var report = _repo.Validate();

        Assert.Contains(report.Errors, e => e.Message == "The parent chain of 'language' loops back to 'language'.");
    }

    [Fact]
    public void Mirror_cannot_exceed_total_nodes()
    {
        _repo.Replace(TestRepo.RoadmapPath, "total_nodes: 5", "total_nodes: 2");

        _repo.AssertError(TestRepo.RoadmapPath, "source:", "The mirror holds 3 nodes, more than total_nodes (2).");
    }

    [Fact]
    public void Broken_roadmap_does_not_cascade_into_reference_errors()
    {
        _repo.Replace(TestRepo.RoadmapPath, "areas: [C# language features]", "areas: [C#, language features]");

        var report = _repo.Validate();

        Assert.NotEmpty(report.Errors);
        Assert.All(report.Errors, e => Assert.Equal(TestRepo.RoadmapPath, e.File));
    }

    [Fact]
    public void Duplicate_roadmap_ids_are_reported()
    {
        _repo.Write("roadmaps/copy.yaml", File.ReadAllText(Path.Combine(_repo.Root, TestRepo.RoadmapPath)));

        _repo.AssertError("roadmaps/copy.yaml", "id: sample", "Roadmap id 'sample' must match the file name 'copy'.");
        _repo.AssertError(TestRepo.RoadmapPath, "id: sample", "Duplicate roadmap id 'sample'.");
    }
}
