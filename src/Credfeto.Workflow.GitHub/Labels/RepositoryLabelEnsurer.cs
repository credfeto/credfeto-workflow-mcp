using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Workflow.GitHub.Interfaces;
using Credfeto.Workflow.GitHub.Interfaces.Exceptions;
using Credfeto.Workflow.GitHub.Interfaces.Models;
using Credfeto.Workflow.GitHub.Interfaces.Validation;
using Credfeto.Workflow.GitHub.Issues;
using Credfeto.Workflow.GitHub.Json;

namespace Credfeto.Workflow.GitHub.Labels;

// The labels the call needs are created first, so the ones it cannot do without are tried before the rest of the file.
// Only a label with a known definition is created with the board token: any other is created uncoloured with the
// caller's token alone, as before the label definitions were read
public sealed class RepositoryLabelEnsurer : IRepositoryLabelEnsurer
{
    private readonly IBoardLabelCreator _boardLabelCreator;
    private readonly IGitHubRestClient _restClient;

    public RepositoryLabelEnsurer(IGitHubRestClient restClient, IBoardLabelCreator boardLabelCreator)
    {
        this._restClient = restClient;
        this._boardLabelCreator = boardLabelCreator;
    }

    public async ValueTask<IReadOnlyList<string>> EnsureAsync(
        string repository,
        IReadOnlyList<string> neededLabels,
        CancellationToken cancellationToken
    )
    {
        string validRepository = GitHubNames.Repository(value: repository, parameterName: nameof(repository));

        HashSet<string> present =
        [
            with(StringComparer.OrdinalIgnoreCase),
            .. await this.RepositoryLabelsAsync(repository: validRepository, cancellationToken: cancellationToken),
        ];

        string[] missing =
        [
            .. neededLabels.Where(label => !present.Contains(label)).Distinct(StringComparer.OrdinalIgnoreCase),
        ];

        if (missing.Length == 0)
        {
            return [];
        }

        IReadOnlyList<StandardLabel>? defined = await this.ReadDefinedLabelsAsync(
            repository: validRepository,
            cancellationToken: cancellationToken
        );

        List<string> created = [];
        LabelFailure? neededFailure = null;

        foreach (LabelTarget target in Targets(missing: missing, defined: defined, present: present))
        {
            CreateOutcome outcome = await this.TryCreateAsync(
                repository: validRepository,
                target: target,
                cancellationToken: cancellationToken
            );

            if (outcome.Created)
            {
                created.Add(target.Name);
            }
            else if (outcome.Failure is { } failure && target.Needed)
            {
                neededFailure ??= new(Name: target.Name, Exception: failure);
            }
        }

        // The label has passed the caller's usage and leak checks, so it is safe to name; the upstream detail stays in
        // the inner exception for diagnostics. Labels the call did not ask for are never named in a failure
        return neededFailure is { } neededLabelFailure
            ? throw new RepositoryLabelsException(
                message: $"could not create the label '{neededLabelFailure.Name}' in {validRepository}",
                innerException: neededLabelFailure.Exception
            )
            : created;
    }

    private static IEnumerable<LabelTarget> Targets(
        IReadOnlyList<string> missing,
        IReadOnlyList<StandardLabel>? defined,
        HashSet<string> present
    )
    {
        // Sort order: as listed in the file, the first of any repeated name kept
        StandardLabel[] definitions =
        [
            .. (defined ?? []).DistinctBy(
                keySelector: static label => label.Name,
                comparer: StringComparer.OrdinalIgnoreCase
            ),
        ];

        Dictionary<string, StandardLabel> byName = definitions.ToDictionary(
            keySelector: static label => label.Name,
            comparer: StringComparer.OrdinalIgnoreCase
        );

        HashSet<string> needed = [with(StringComparer.OrdinalIgnoreCase), .. missing];

        return missing
            .Select(label =>
            {
                StandardLabel? fromFile = byName.GetValueOrDefault(label);
                StandardLabel? definition = fromFile ?? StandardLabels.FindDefinition(label);

                return new LabelTarget(Name: label, Definition: definition, Needed: true);
            })
            .Concat(
                definitions
                    .Where(label => !present.Contains(label.Name) && !needed.Contains(label.Name))
                    .Select(static label => new LabelTarget(Name: label.Name, Definition: label, Needed: false))
            );
    }

    private async ValueTask<CreateOutcome> TryCreateAsync(
        string repository,
        LabelTarget target,
        CancellationToken cancellationToken
    )
    {
        try
        {
            bool created = await LabelCreation.CreateAsync(
                restClient: this._restClient,
                repository: repository,
                name: target.Name,
                definition: target.Definition,
                cancellationToken: cancellationToken
            );

            return new(Created: created, Failure: null);
        }
        catch (HttpRequestException exception)
            when (IsRefused(exception)
                && target is { Definition: { } definition }
                && this._boardLabelCreator.IsConfigured
            )
        {
            return await this.TryCreateWithBoardTokenAsync(
                repository: repository,
                label: definition with
                {
                    Name = target.Name,
                },
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (LabelCreation.IsUpstreamFailure(exception))
        {
            return new(Created: false, Failure: exception);
        }
    }

    private async ValueTask<CreateOutcome> TryCreateWithBoardTokenAsync(
        string repository,
        StandardLabel label,
        CancellationToken cancellationToken
    )
    {
        try
        {
            bool created = await this._boardLabelCreator.CreateLabelAsync(
                repository: repository,
                label: label,
                cancellationToken: cancellationToken
            );

            return new(Created: created, Failure: null);
        }
        catch (LabelWriteException exception)
        {
            return new(Created: false, Failure: exception);
        }
    }

    // A token that may open issues but not manage labels is refused with 403, or 404 when it cannot see the endpoint
    private static bool IsRefused(HttpRequestException exception)
    {
        return exception.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound;
    }

    private async ValueTask<IReadOnlyList<StandardLabel>?> ReadDefinedLabelsAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        string? text = await this.ReadLabelsFileAsync(repository: repository, cancellationToken: cancellationToken);

        return text is null ? null : LabelsYamlParser.Parse(text);
    }

    // Only a refusal is retried with the board token: a 404 means the file does not exist, as the caller's token has
    // just listed the repository's labels, so reading it again would only cost a call
    private async ValueTask<string?> ReadLabelsFileAsync(string repository, CancellationToken cancellationToken)
    {
        try
        {
            return await LabelCreation.ReadLabelsFileAsync(
                restClient: this._restClient,
                repository: repository,
                cancellationToken: cancellationToken
            );
        }
        catch (HttpRequestException exception)
            when (exception.StatusCode == HttpStatusCode.Forbidden && this._boardLabelCreator.IsConfigured)
        {
            return await this._boardLabelCreator.ReadLabelsFileAsync(
                repository: repository,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (LabelCreation.IsUpstreamFailure(exception))
        {
            // Without the file only the standard labels can be created, which is what the call needs
            return null;
        }
    }

    private async ValueTask<IReadOnlyList<string>> RepositoryLabelsAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        try
        {
            IReadOnlyList<IssueLabelResponse?> labels = await this._restClient.GetAllPagesAsync(
                relativeUri: $"repos/{repository}/labels?per_page=100",
                pageTypeInfo: GitHubJsonContext.Default.IssueLabelResponseArray,
                cancellationToken: cancellationToken
            );

            return
            [
                .. labels.Select(static label =>
                    label?.Name ?? throw new GitHubInvalidResponseException("GitHub returned a label without a name")
                ),
            ];
        }
        catch (Exception exception) when (LabelCreation.IsUpstreamFailure(exception))
        {
            // The upstream detail stays in the inner exception for diagnostics; callers only see the fixed message
            throw new RepositoryLabelsException(
                message: $"could not read the labels of {repository}",
                innerException: exception
            );
        }
    }

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Name}: needed {Needed}")]
    private readonly record struct LabelTarget(string Name, StandardLabel? Definition, bool Needed);

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("Created: {Created}")]
    private readonly record struct CreateOutcome(bool Created, Exception? Failure);

    [StructLayout(LayoutKind.Auto)]
    [DebuggerDisplay("{Name}")]
    private readonly record struct LabelFailure(string Name, Exception Exception);
}
