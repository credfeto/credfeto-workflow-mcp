using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Board.Fields;
using Credfeto.Workflow.GitHub.Http;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Json;
using Credfeto.Workflow.GitHub.Leaks;

namespace Credfeto.Workflow.GitHub.Board;

// Writes with the caller's token. The fields holding the workflow status are refused by name before any GitHub call,
// and the human-only state is refused as an option on any field, so nothing here can move an item to Approved
public sealed class WorkflowBoardItemWriter : IWorkflowBoardItemWriter
{
    private const string FIELDS_QUERY =
        "query($p:ID!){node(id:$p){... on ProjectV2{fields(first:100){nodes{... on ProjectV2FieldCommon{id name dataType} ... on ProjectV2SingleSelectField{options{id name}}} pageInfo{hasNextPage endCursor}}}}}";

    private const string SET_FIELD =
        "mutation($p:ID!,$i:ID!,$f:ID!,$v:ProjectV2FieldValue!){updateProjectV2ItemFieldValue(input:{projectId:$p,itemId:$i,fieldId:$f,value:$v}){projectV2Item{id}}}";

    private const string TEXT_TYPE = "TEXT";
    private const string NUMBER_TYPE = "NUMBER";
    private const string SINGLE_SELECT_TYPE = "SINGLE_SELECT";

    // The built-in Status field and the legacy field older boards kept the workflow state in
    private static readonly IReadOnlyList<string> StatusFieldNames = ["Status", "Workflow Status"];

    private readonly IWorkflowBoardResolver _boardResolver;
    private readonly IRepositoryProjectCache _cache;
    private readonly IGitHubGraphQlClient _graphQlClient;
    private readonly ILeakChecker _leakChecker;

    public WorkflowBoardItemWriter(
        IGitHubGraphQlClient graphQlClient,
        IWorkflowBoardResolver boardResolver,
        IRepositoryProjectCache cache,
        ILeakChecker leakChecker
    )
    {
        this._graphQlClient = graphQlClient;
        this._boardResolver = boardResolver;
        this._cache = cache;
        this._leakChecker = leakChecker;
    }

    public ValueTask<WorkflowItemAddResult> AddItemAsync(
        string repository,
        int? pullRequest,
        int? issue,
        CancellationToken cancellationToken
    )
    {
        // Everything is checked before the first request is made
        BoardTarget target = new(
            Repository: GitHubNames.Repository(value: repository, parameterName: nameof(repository)),
            WorkItem: BoardWorkItem.Validate(pullRequest: pullRequest, issue: issue)
        );

        return this.AddOrFailAsync(target: target, cancellationToken: cancellationToken);
    }

    public ValueTask<WorkflowFieldSetResult> SetFieldAsync(
        string repository,
        int? pullRequest,
        int? issue,
        string field,
        WorkflowFieldValue value,
        CancellationToken cancellationToken
    )
    {
        // Everything is checked before the first request is made, so a refused field or value never reaches GitHub
        BoardTarget target = new(
            Repository: GitHubNames.Repository(value: repository, parameterName: nameof(repository)),
            WorkItem: BoardWorkItem.Validate(pullRequest: pullRequest, issue: issue)
        );
        string fieldName = ValidFieldName(field);
        WorkflowFieldValue validValue = ValidValue(value);

        return this.SetOrFailAsync(
            target: target,
            fieldName: fieldName,
            value: validValue,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<WorkflowItemAddResult> AddOrFailAsync(
        BoardTarget target,
        CancellationToken cancellationToken
    )
    {
        string action = $"add {target.Url} to the Workflow board";

        try
        {
            string contentId = await this.ReadContentIdAsync(target: target, cancellationToken: cancellationToken);
            (WorkflowProject project, string itemId) = await this.AddToBoardAsync(
                target: target,
                contentId: contentId,
                cancellationToken: cancellationToken
            );

            return new(ItemUrl: target.Url, ProjectNumber: project.Number, ItemId: itemId);
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            throw Failure(target: target, action: action, exception: exception);
        }
    }

    private async ValueTask<WorkflowFieldSetResult> SetOrFailAsync(
        BoardTarget target,
        string fieldName,
        WorkflowFieldValue value,
        CancellationToken cancellationToken
    )
    {
        string action = $"set the {fieldName} of {target.Url}";

        await this.CheckTextAsync(target: target, value: value, cancellationToken: cancellationToken);

        try
        {
            (WorkflowProject project, ItemFieldNode field) = await this.ReadFieldAsync(
                target: target,
                fieldName: fieldName,
                cancellationToken: cancellationToken
            );
            (FieldValueInput input, string shown) = Input(field: field, fieldName: fieldName, value: value);
            string itemId = await this.WriteFieldAsync(
                target: target,
                project: project,
                fieldId: field.Id ?? string.Empty,
                input: input,
                cancellationToken: cancellationToken
            );

            return new(
                ItemUrl: target.Url,
                ProjectNumber: project.Number,
                ItemId: itemId,
                Field: UpstreamText.ReplaceLineBreaking(field.Name ?? fieldName),
                Value: shown
            );
        }
        catch (Exception exception) when (IsUpstreamFailure(exception))
        {
            throw Failure(target: target, action: action, exception: exception);
        }
    }

    // A text value is written where anyone who can see the board reads it, so it gets the leak check a title does
    private async ValueTask CheckTextAsync(
        BoardTarget target,
        WorkflowFieldValue value,
        CancellationToken cancellationToken
    )
    {
        if (value.Text is null)
        {
            return;
        }

        LeakRefusal? refusal = this._leakChecker.CheckValue(subject: LeakSubject.TEXT, value: value.Text)
            ?? await this._leakChecker.CheckRepositoryReferencesAsync(
                repository: target.Repository,
                subject: LeakSubject.TEXT,
                text: value.Text,
                cancellationToken: cancellationToken
            );

        if (refusal is not null)
        {
            // The refused text is never echoed back: only the rule is reported
            throw new WorkflowFieldRefusedException($"the text was refused: {LeakRuleNames.Name(refusal.Rule)}");
        }
    }

    private async ValueTask<(WorkflowProject Project, string ItemId)> AddToBoardAsync(
        BoardTarget target,
        string contentId,
        CancellationToken cancellationToken
    )
    {
        WorkflowProject project = await this._boardResolver.ResolveAsync(
            repository: target.Repository,
            cancellationToken: cancellationToken
        );

        try
        {
            return (
                project,
                await this.AddItemAsync(
                    target: target,
                    project: project,
                    contentId: contentId,
                    cancellationToken: cancellationToken
                )
            );
        }
        catch (GitHubGraphQlException exception) when (BoardGraphQlErrors.IsStale(exception))
        {
            // The cached board was deleted or replaced, so it is looked up again once; a further failure is reported
            this._boardResolver.Invalidate(target.Repository);
        }

        project = await this._boardResolver.ResolveAsync(
            repository: target.Repository,
            cancellationToken: cancellationToken
        );

        return (
            project,
            await this.AddItemAsync(
                target: target,
                project: project,
                contentId: contentId,
                cancellationToken: cancellationToken
            )
        );
    }

    private async ValueTask<(WorkflowProject Project, ItemFieldNode Field)> ReadFieldAsync(
        BoardTarget target,
        string fieldName,
        CancellationToken cancellationToken
    )
    {
        WorkflowProject project = await this._boardResolver.ResolveAsync(
            repository: target.Repository,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<ItemFieldNode>? fields = await this.ReadFieldsAsync(
            project: project,
            cancellationToken: cancellationToken
        );

        if (fields is null)
        {
            // The cached board was deleted or replaced, so it is looked up again once; a further failure is reported
            this._boardResolver.Invalidate(target.Repository);

            project = await this._boardResolver.ResolveAsync(
                repository: target.Repository,
                cancellationToken: cancellationToken
            );

            fields = await this.ReadFieldsAsync(project: project, cancellationToken: cancellationToken)
                ?? throw new GitHubInvalidResponseException("GitHub did not return the Workflow board");
        }

        return (project, FindField(fields: fields, fieldName: fieldName, project: project, target: target));
    }

    // Null when GitHub no longer resolves the board's id
    private async ValueTask<IReadOnlyList<ItemFieldNode>?> ReadFieldsAsync(
        WorkflowProject project,
        CancellationToken cancellationToken
    )
    {
        ItemFieldsQueryData data;

        try
        {
            ItemFieldsQueryVariables variables = new(project.ProjectNodeId);
            JsonTypeInfo<ItemFieldsQueryVariables> variablesTypeInfo = GitHubJsonContext
                .Default
                .ItemFieldsQueryVariables;
            JsonTypeInfo<ItemFieldsQueryData> dataTypeInfo = GitHubJsonContext.Default.ItemFieldsQueryData;

            data = await this._graphQlClient.ExecuteAsync(
                query: FIELDS_QUERY,
                variables: variables,
                variablesTypeInfo: variablesTypeInfo,
                dataTypeInfo: dataTypeInfo,
                cancellationToken: cancellationToken
            );
        }
        catch (GitHubGraphQlException exception) when (BoardGraphQlErrors.IsStale(exception))
        {
            return null;
        }

        if (data.Node is null)
        {
            return null;
        }

        ItemFieldsConnection connection = data.Node.Fields
            ?? throw new GitHubInvalidResponseException("GitHub returned the board without its fields");

        // A board has at most 50 fields, so a second page means the answer cannot be trusted
        return connection.PageInfo is { HasNextPage: false }
            ? [.. (connection.Nodes ?? []).OfType<ItemFieldNode>()]
            : throw new GitHubInvalidResponseException("GitHub returned an incomplete list of fields");
    }

    private async ValueTask<string> WriteFieldAsync(
        BoardTarget target,
        WorkflowProject project,
        string fieldId,
        FieldValueInput input,
        CancellationToken cancellationToken
    )
    {
        string? cachedItemId = this._cache.GetItemId(
            repository: target.Repository,
            kind: target.WorkItem.Kind,
            number: target.WorkItem.Number
        );

        if (cachedItemId is not null)
        {
            try
            {
                await this.UpdateFieldAsync(
                    project: project,
                    itemId: cachedItemId,
                    fieldId: fieldId,
                    input: input,
                    cancellationToken: cancellationToken
                );

                return cachedItemId;
            }
            catch (GitHubGraphQlException exception) when (BoardGraphQlErrors.IsStale(exception))
            {
                // The board was just read, so it is the cached item that was removed; it is added again once
                this._cache.Invalidate(target.Repository);
            }
        }

        // Adding an item already on the board returns its existing id, so this never makes a second card
        string contentId = await this.ReadContentIdAsync(target: target, cancellationToken: cancellationToken);
        string itemId = await this.AddItemAsync(
            target: target,
            project: project,
            contentId: contentId,
            cancellationToken: cancellationToken
        );

        await this.UpdateFieldAsync(
            project: project,
            itemId: itemId,
            fieldId: fieldId,
            input: input,
            cancellationToken: cancellationToken
        );

        return itemId;
    }

    private async ValueTask<string> ReadContentIdAsync(BoardTarget target, CancellationToken cancellationToken)
    {
        string query =
            target.WorkItem.Kind == WorkItemKind.PULL_REQUEST
                ? BoardWriter.PULL_REQUEST_NODE_ID_QUERY
                : BoardWriter.ISSUE_NODE_ID_QUERY;
        StatusQueryVariables variables = new(Owner: target.Owner, Name: target.Name, Number: target.WorkItem.Number);
        JsonTypeInfo<StatusQueryVariables> variablesTypeInfo = GitHubJsonContext.Default.StatusQueryVariables;
        JsonTypeInfo<NodeIdQueryData> dataTypeInfo = GitHubJsonContext.Default.NodeIdQueryData;

        NodeIdQueryData data = await this._graphQlClient.ExecuteAsync(
            query: query,
            variables: variables,
            variablesTypeInfo: variablesTypeInfo,
            dataTypeInfo: dataTypeInfo,
            cancellationToken: cancellationToken
        );

        NodeIdQueryRepository found = data.Repository ?? throw RepositoryNotFound(target: target, innerException: null);
        string? contentId = (found.Item ?? throw WorkItemNotFound(target: target, innerException: null)).Id;

        return BoardMutations.IsNodeId(contentId)
            ? contentId
            : throw new GitHubInvalidResponseException("GitHub returned an invalid work item id");
    }

    private async ValueTask<string> AddItemAsync(
        BoardTarget target,
        WorkflowProject project,
        string contentId,
        CancellationToken cancellationToken
    )
    {
        AddItemMutationVariables variables = new(Project: project.ProjectNodeId, Content: contentId);
        JsonTypeInfo<AddItemMutationVariables> variablesTypeInfo = GitHubJsonContext.Default.AddItemMutationVariables;
        JsonTypeInfo<AddItemMutationData> dataTypeInfo = GitHubJsonContext.Default.AddItemMutationData;

        AddItemMutationData data = await this._graphQlClient.ExecuteAsync(
            query: BoardMutations.ADD_ITEM,
            variables: variables,
            variablesTypeInfo: variablesTypeInfo,
            dataTypeInfo: dataTypeInfo,
            cancellationToken: cancellationToken
        );

        string? itemId = data.AddProjectV2ItemById?.Item?.Id;

        if (!BoardMutations.IsNodeId(itemId))
        {
            throw new GitHubInvalidResponseException("the added project item was missing");
        }

        this._cache.SetItemId(
            repository: target.Repository,
            kind: target.WorkItem.Kind,
            number: target.WorkItem.Number,
            itemId: itemId
        );

        return itemId;
    }

    private async ValueTask UpdateFieldAsync(
        WorkflowProject project,
        string itemId,
        string fieldId,
        FieldValueInput input,
        CancellationToken cancellationToken
    )
    {
        FieldValueMutationVariables variables = new(
            Project: project.ProjectNodeId,
            Item: itemId,
            Field: fieldId,
            Value: input
        );
        JsonTypeInfo<FieldValueMutationVariables> variablesTypeInfo = GitHubJsonContext
            .Default
            .FieldValueMutationVariables;
        JsonTypeInfo<UpdateItemMutationData> dataTypeInfo = GitHubJsonContext.Default.UpdateItemMutationData;

        UpdateItemMutationData data = await this._graphQlClient.ExecuteAsync(
            query: SET_FIELD,
            variables: variables,
            variablesTypeInfo: variablesTypeInfo,
            dataTypeInfo: dataTypeInfo,
            cancellationToken: cancellationToken
        );

        if (data.UpdateProjectV2ItemFieldValue?.ProjectV2Item?.Id is null)
        {
            throw new GitHubInvalidResponseException("the updated project item was missing");
        }
    }

    private static ItemFieldNode FindField(
        IReadOnlyList<ItemFieldNode> fields,
        string fieldName,
        WorkflowProject project,
        BoardTarget target
    )
    {
        ItemFieldNode field = FindByName(items: fields, name: fieldName, nameOf: static node => node.Name)
            ?? throw new WorkflowFieldNotFoundException(
                $"project {project.Number.ToString(CultureInfo.InvariantCulture)} linked to {target.Repository} has no field named {fieldName}"
            );

        return BoardMutations.IsNodeId(field.Id)
            ? field
            : throw new GitHubInvalidResponseException("GitHub returned a field without a valid id");
    }

    // An exact match wins; otherwise the name matches in any case, as long as only one does
    private static T? FindByName<T>(IReadOnlyList<T> items, string name, Func<T, string?> nameOf)
        where T : class
    {
        T? exact = items.FirstOrDefault(item => StringComparer.Ordinal.Equals(x: nameOf(item), y: name));

        if (exact is not null)
        {
            return exact;
        }

        IReadOnlyList<T> matches =
        [
            .. items.Where(item => StringComparer.OrdinalIgnoreCase.Equals(x: nameOf(item), y: name)),
        ];

        return matches.Count == 1 ? matches[0] : null;
    }

    private static (FieldValueInput Input, string Shown) Input(
        ItemFieldNode field,
        string fieldName,
        WorkflowFieldValue value
    )
    {
        return field.DataType switch
        {
            TEXT_TYPE => TextInput(fieldName: fieldName, value: value),
            NUMBER_TYPE => NumberInput(fieldName: fieldName, value: value),
            SINGLE_SELECT_TYPE => OptionInput(field: field, fieldName: fieldName, value: value),
            _ => throw new WorkflowFieldRefusedException(
                $"the {fieldName} field is not a text, number or single-select field, so it cannot be set"
            ),
        };
    }

    private static (FieldValueInput Input, string Shown) TextInput(string fieldName, WorkflowFieldValue value)
    {
        string text = value.Text ?? throw WrongValue(fieldName: fieldName, kind: "text", parameterName: "text");

        return (new(Text: text, Number: null, SingleSelectOptionId: null), text);
    }

    private static (FieldValueInput Input, string Shown) NumberInput(string fieldName, WorkflowFieldValue value)
    {
        double number = value.Number ?? throw WrongValue(fieldName: fieldName, kind: "number", parameterName: "number");

        return (
            new(Text: null, Number: number, SingleSelectOptionId: null),
            number.ToString(CultureInfo.InvariantCulture)
        );
    }

    private static (FieldValueInput Input, string Shown) OptionInput(
        ItemFieldNode field,
        string fieldName,
        WorkflowFieldValue value
    )
    {
        string optionName = value.Option
            ?? throw WrongValue(fieldName: fieldName, kind: "single-select", parameterName: "option");

        IReadOnlyList<ItemFieldOptionNode> options = [.. (field.Options ?? []).OfType<ItemFieldOptionNode>()];

        ItemFieldOptionNode option = FindByName(items: options, name: optionName, nameOf: static node => node.Name)
            ?? throw new WorkflowFieldOptionNotFoundException(
                $"the {fieldName} field has no option named {optionName}"
            );

        return BoardMutations.IsNodeId(option.Id)
            ? (
                new(Text: null, Number: null, SingleSelectOptionId: option.Id),
                UpstreamText.ReplaceLineBreaking(option.Name ?? optionName)
            )
            : throw new GitHubInvalidResponseException("GitHub returned an option without a valid id");
    }

    private static string ValidFieldName(string field)
    {
        string name = string.IsNullOrWhiteSpace(field)
            ? throw ParameterValidationException.For(parameterName: nameof(field), rule: "must not be empty")
            : field.Trim();

        return StatusFieldNames.Contains(value: name, comparer: StringComparer.OrdinalIgnoreCase)
            ? throw new WorkflowFieldRefusedException(
                $"the {name} field holds the workflow status, which this tool never sets; use workflow_status_set"
            )
            : name;
    }

    private static WorkflowFieldValue ValidValue(WorkflowFieldValue value)
    {
        int given = (value.Text is null ? 0 : 1) + (value.Number is null ? 0 : 1) + (value.Option is null ? 0 : 1);

        if (given != 1)
        {
            throw ParameterValidationException.For(
                parameterName: "text",
                rule: "exactly one of text, number or option must be given"
            );
        }

        if (value.Number is { } number && !double.IsFinite(number))
        {
            throw ParameterValidationException.For(parameterName: "number", rule: "must be a finite number");
        }

        if (value.Option is null)
        {
            return value;
        }

        string option = string.IsNullOrWhiteSpace(value.Option)
            ? throw ParameterValidationException.For(parameterName: "option", rule: "must not be empty")
            : value.Option.Trim();

        return WorkflowStates.IsHumanOnly(option) ? throw HumanOnlyRefused() : value with { Option = option };
    }

    private static WorkflowFieldRefusedException HumanOnlyRefused()
    {
        return new("only a human can move an item to " + WorkflowStates.APPROVED + ", on the board");
    }

    private static ParameterValidationException WrongValue(string fieldName, string kind, string parameterName)
    {
        return ParameterValidationException.For(
            parameterName: parameterName,
            rule: $"must be given, because {fieldName} is a {kind} field"
        );
    }

    private static bool IsUpstreamFailure(Exception exception)
    {
        return exception is GitHubGraphQlException or GitHubInvalidResponseException or HttpRequestException;
    }

    // Each message is fixed text or validated caller input; the upstream detail stays in the inner exception
    private static Exception Failure(BoardTarget target, string action, Exception exception)
    {
        if (exception is GitHubGraphQlException graphQl)
        {
            if (BoardGraphQlErrors.IsRepositoryNotFound(graphQl))
            {
                return RepositoryNotFound(target: target, innerException: exception);
            }

            if (BoardGraphQlErrors.IsWorkItemNotFound(graphQl))
            {
                return WorkItemNotFound(target: target, innerException: exception);
            }

            if (BoardGraphQlErrors.IsRefused(graphQl))
            {
                return new WorkflowBoardPermissionException(
                    message: $"GitHub refused the caller's token permission to {action}",
                    innerException: exception
                );
            }
        }

        return new BoardWriteException(message: $"could not {action}", innerException: exception);
    }

    private static RepositoryNotFoundException RepositoryNotFound(BoardTarget target, Exception? innerException)
    {
        return new(
            message: $"the repository {target.Repository} was not found, or the caller cannot see it",
            innerException: innerException
        );
    }

    private static Exception WorkItemNotFound(BoardTarget target, Exception? innerException)
    {
        string message = $"{target.Url} was not found, or the caller cannot see it";

        return target.WorkItem.Kind == WorkItemKind.PULL_REQUEST
            ? new PullRequestNotFoundException(message: message, innerException: innerException)
            : new IssueNotFoundException(message: message, innerException: innerException);
    }
}
