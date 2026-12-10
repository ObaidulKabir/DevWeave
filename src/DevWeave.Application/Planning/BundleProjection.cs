using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DevWeave.Application.SourceControl;
using DevWeave.Domain.Schema.Templates;

namespace DevWeave.Application.Planning;

/// <summary>The bundle as agents and Studio read it: sections in the order they are needed, each saying what it is for.</summary>
public static class BundleProjection
{
    private const string Note =
        "Build what is under build. The other sections are what it touches and what it must respect, not extra work. " +
        "connections say how an item came to be here. answers are what a reviewer asked about it and was told. types says what each kind of item is. An item without content is only named. To read one of those, or one under leftOut, " +
        "call get_implementation_bundle with its id as knowledgeItemId.";

    private const int MaxAnswerChars = 1_000;

    // Written out here, so agents and Studio get the same answer, without a null for everything that does not apply.
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static JsonElement Project(ImplementationBundle bundle) => JsonSerializer.SerializeToElement(Body(bundle), Options);

    private static object Body(ImplementationBundle bundle) => new
    {
        workItem = bundle.Work is null ? null : new { id = bundle.Work.Id.Value, bundle.Work.Key, bundle.Work.Title, bundle.Work.Description },
        bundle.Warnings,
        history = bundle.History.Count == 0 ? null : bundle.History.Select(entry => new { entry.Who, entry.What, entry.Reason, entry.At }).ToArray(),
        pullRequests = bundle.PullRequests.Count == 0 ? null : bundle.PullRequests.Select(PullRequestAdvice.ForAgent).ToArray(),
        pullRequestRule = bundle.PullRequestRule,
        sections = bundle.Entries.GroupBy(entry => entry.Section).Select(group => new
        {
            section = char.ToLowerInvariant(group.Key.ToString()[0]) + group.Key.ToString()[1..],
            title = TitleOf(group.Key),
            items = group.Select(Entry).ToArray(),
        }).ToArray(),
        // What each kind of item is, once, so nobody has to know the catalogue to read the content.
        types = bundle.Entries.Select(entry => KnowledgeTemplates.Find(entry.Item.TypeId)).OfType<KnowledgeTemplate>().DistinctBy(template => template.TypeId)
            .ToDictionary(template => template.Name, template => template.UseFor),
        bundle.Technology,
        leftOut = bundle.LeftOut.Select(item => new { id = item.Id.Value, item.Key, item.Title, item.TypeId }).ToArray(),
        withheld = bundle.Withheld == 0 ? (int?)null : bundle.Withheld,
        note = Note,
    };

    public static string TitleOf(BundleSection section) => section switch
    {
        BundleSection.Build => "What to build",
        BundleSection.OpenPoints => "Not settled yet",
        BundleSection.Checks => "How it is checked",
        BundleSection.Requirements => "What it has to do",
        BundleSection.Parts => "Parts of the design involved",
        BundleSection.Rules => "What must be followed",
        BundleSection.Contracts => "Interfaces and other systems",
        BundleSection.Data => "Data",
        BundleSection.Behaviour => "Flows, states and events",
        BundleSection.Access => "Who may use it",
        BundleSection.Operation => "Where it runs",
        BundleSection.Terms => "Words with a fixed meaning",
        BundleSection.Purpose => "Why it exists",
        _ => "Also connected",
    };

    private static object Entry(BundleEntry entry) => new
    {
        id = entry.Item.Id.Value,
        entry.Item.Key,
        entry.Item.Title,
        entry.Item.TypeId,
        type = KnowledgeTemplates.Find(entry.Item.TypeId)?.Name,
        entry.RevisionNumber,
        entry.Approved,
        connections = entry.Connections.Select(connection =>
            Sentence(connection.Reads) +
            (connection.Details is null ? "" : $" {Sentence(connection.Details)}") +
            (string.IsNullOrWhiteSpace(connection.Rationale) ? "" : $" Because: {connection.Rationale}")).ToArray(),
        // As an object where it is complete, so nobody has to parse text inside the answer.
        content = entry.Content is null ? null : entry.Clipped ? (object)entry.Content : InOrder(entry) ?? (object)entry.Content,
        clipped = entry.Clipped ? true : (bool?)null,
        noContentYet = !entry.Mention && entry.Content is null && !entry.NotAllowed ? true : (bool?)null,
        contentWithheld = entry.NotAllowed ? "It holds source code or a secret, which is not given to agents. Ask a person what it says." : null,
        answers = entry.Answers.Count == 0 ? null : entry.Answers.Select(question => new
        {
            about = question.Field,
            question = ImplementationBundles.Clip(question.Text, MaxAnswerChars),
            answer = ImplementationBundles.Clip(question.Answer!, MaxAnswerChars),
        }).ToArray(),
    };

    /// <summary>A title can end in a question mark, and then it needs no full stop.</summary>
    private static string Sentence(string text) => text.Length > 0 && text[^1] is '.' or '?' or '!' ? text : text + ".";

    /// <summary>The content with its fields in the order the template lists them. The database does not keep the order they were written in.</summary>
    private static JsonObject? InOrder(BundleEntry entry)
    {
        if (ImplementationBundles.Parse(entry.Content) is not { } content)
            return null;
        var fields = KnowledgeTemplates.Find(entry.Item.TypeId)?.Fields.Select(field => field.Name).ToList() ?? [];
        int Rank(string name) => fields.IndexOf(name) is var index and >= 0 ? index : fields.Count;
        return new JsonObject(content
            .OrderBy(property => Rank(property.Key))
            .ThenBy(property => property.Key == KnowledgeFacets.PropertyName)
            .Select(property => KeyValuePair.Create(property.Key, property.Value?.DeepClone())));
    }
}
