using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.Data.Models.Models;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.Mcp.Modes;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Credfeto.Workflow.Mcp;

// The Projects v2 item and field writes (every mode) and the project administration tools (Admin mode only). None
// of them can move an item to the human-only workflow state
public sealed partial class WorkflowMcpTools
{
    [McpServerTool(
        Name = "workflow_item_add",
        Title = "Workflow item add",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Adds an issue or pull request to the repository's Workflow board by number without setting any field, so its Status is left as it is; an item already on the board keeps its card. Returns the item URL, the project number and the board item id"
    )]
    public static Task<WorkflowItemAddResult> WorkflowItemAddAsync(
        [Description("The repository, as owner/name")] string repo,
        IWorkflowBoardItemWriter writer,
        [Description("The pull request number; give exactly one of pr or issue")] int? pr = null,
        [Description("The issue number; give exactly one of pr or issue")] int? issue = null,
        CancellationToken cancellationToken = default
    )
    {
        return ReportBoardFailuresAsync(
            call: () =>
                writer.AddItemAsync(
                    repository: repo,
                    pullRequest: pr,
                    issue: issue,
                    cancellationToken: cancellationToken
                ),
            isReported: IsBoardItemError
        );
    }

    [McpServerTool(
        Name = "workflow_field_set",
        Title = "Workflow field set",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.All)]
    [Description(
        "Sets a text, number or single-select field on an issue's or pull request's card on the repository's Workflow board, adding the item to the board first if it is not on it; give exactly one of text, number or option. Refuses the Status field (use workflow_status_set) and Approved as an option of any field, before any GitHub call: only a human can move an item to Approved, on the board"
    )]
    public static Task<WorkflowFieldSetResult> WorkflowFieldSetAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The field's name on the board; Status is refused")] string field,
        IWorkflowBoardItemWriter writer,
        [Description("The pull request number; give exactly one of pr or issue")] int? pr = null,
        [Description("The issue number; give exactly one of pr or issue")] int? issue = null,
        [Description("The value of a text field")] string? text = null,
        [Description("The value of a number field")] double? number = null,
        [Description("The name of the option to pick on a single-select field, in any case; Approved is refused")]
            string? option = null,
        CancellationToken cancellationToken = default
    )
    {
        // Refused here as well as in the writer, so the human-only state never reaches any GitHub call
        return WorkflowStates.IsHumanOnly(option?.Trim())
            ? throw new McpException(HUMAN_ONLY_STATUS_REFUSAL)
            : ReportBoardFailuresAsync(
                call: () =>
                    writer.SetFieldAsync(
                        repository: repo,
                        pullRequest: pr,
                        issue: issue,
                        field: field,
                        value: new(Text: text, Number: number, Option: option),
                        cancellationToken: cancellationToken
                    ),
                isReported: IsBoardFieldError
            );
    }

    [McpServerTool(
        Name = "workflow_project_create",
        Title = "Workflow project create",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.Admin)]
    [Description(
        "Makes sure a repository has its Workflow board: returns the linked board, or creates one exactly as the first board write would (with the server's board token, the workflow states as its Status options) when none is linked. Returns the owner, number and node id, and whether it was created by this call. Only in X-Mode Admin"
    )]
    public static Task<WorkflowProjectCreateResult> WorkflowProjectCreateAsync(
        [Description("The repository, as owner/name")] string repo,
        IWorkflowProjectAdministration administration,
        CancellationToken cancellationToken = default
    )
    {
        return ReportBoardFailuresAsync(
            call: () => administration.CreateAsync(repository: repo, cancellationToken: cancellationToken),
            isReported: IsProjectCreateError
        );
    }

    [McpServerTool(
        Name = "workflow_project_link",
        Title = "Workflow project link",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.Admin)]
    [Description(
        "Links a project owned by the repository's owner, by its number, to the repository, with the caller's token. Returns the owner, number and node id of the project. Only in X-Mode Admin"
    )]
    public static Task<WorkflowProjectLinkResult> WorkflowProjectLinkAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The number of the owner's project to link, above 0")] int project,
        IWorkflowProjectAdministration administration,
        CancellationToken cancellationToken = default
    )
    {
        return ReportBoardFailuresAsync(
            call: () =>
                administration.LinkAsync(repository: repo, project: project, cancellationToken: cancellationToken),
            isReported: IsProjectAdminError
        );
    }

    [McpServerTool(
        Name = "workflow_project_invite_collaborator",
        Title = "Workflow project invite collaborator",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.Admin)]
    [Description(
        "Adds a GitHub user to the repository's Workflow board as a Reader or Writer, with the caller's token; Admin is not offered. Returns the project number, login and role. Only in X-Mode Admin"
    )]
    public static Task<WorkflowProjectInviteResult> WorkflowProjectInviteCollaboratorAsync(
        [Description("The repository, as owner/name")] string repo,
        [Description("The GitHub login to add")] string login,
        IWorkflowProjectAdministration administration,
        [Description("Reader or Writer, in any case; default Writer")] string role = "Writer",
        CancellationToken cancellationToken = default
    )
    {
        return ReportBoardFailuresAsync(
            call: () =>
                administration.InviteCollaboratorAsync(
                    repository: repo,
                    login: login,
                    role: role,
                    cancellationToken: cancellationToken
                ),
            isReported: IsProjectAdminError
        );
    }

    [McpServerTool(
        Name = "repo_projects_enable",
        Title = "Repo projects enable",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true
    )]
    [InModes(ToolModes.Admin)]
    [Description(
        "Turns the Projects feature on for a repository, with the caller's token; reports whether it changed anything. Only in X-Mode Admin"
    )]
    public static Task<RepoProjectsEnableResult> RepoProjectsEnableAsync(
        [Description("The repository, as owner/name")] string repo,
        IWorkflowProjectAdministration administration,
        CancellationToken cancellationToken = default
    )
    {
        return ReportBoardFailuresAsync(
            call: () => administration.EnableProjectsAsync(repository: repo, cancellationToken: cancellationToken),
            isReported: IsProjectAdminError
        );
    }

    private static async Task<T> ReportBoardFailuresAsync<T>(Func<ValueTask<T>> call, Func<Exception, bool> isReported)
    {
        try
        {
            return await call();
        }
        catch (Exception exception) when (isReported(exception))
        {
            // Every one of these messages is fixed text or validated caller input, never upstream detail, so it is
            // safe to return
            throw new McpException(message: exception.Message, innerException: exception);
        }
    }

    private static bool IsBoardItemError(Exception exception)
    {
        return exception
            is ParameterValidationException
                or RepositoryNotFoundException
                or IssueNotFoundException
                or PullRequestNotFoundException
                or WorkflowBoardNotFoundException
                or WorkflowBoardAmbiguousException
                or WorkflowBoardInvalidException
                or WorkflowBoardPermissionException
                or BoardWriteException;
    }

    private static bool IsBoardFieldError(Exception exception)
    {
        return IsBoardItemError(exception)
            || exception
                is WorkflowFieldNotFoundException
                    or WorkflowFieldRefusedException
                    or WorkflowFieldOptionNotFoundException
                    or LeakCheckFailedException;
    }

    private static bool IsProjectCreateError(Exception exception)
    {
        return exception
            is ParameterValidationException
                or WorkflowBoardAmbiguousException
                or WorkflowBoardInvalidException
                or WorkflowBoardProvisionFailedException
                or WorkflowProjectAdminFailedException;
    }

    private static bool IsProjectAdminError(Exception exception)
    {
        return exception
            is ParameterValidationException
                or RepositoryNotFoundException
                or WorkflowProjectNotFoundException
                or GitHubUserNotFoundException
                or WorkflowBoardNotFoundException
                or WorkflowBoardAmbiguousException
                or WorkflowBoardInvalidException
                or WorkflowBoardPermissionException
                or WorkflowProjectAdminFailedException;
    }
}
