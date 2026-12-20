using System;
using System.Collections.Generic;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Workflow.GitHub.Interfaces;

public interface IGitHubRestClient
{
    ValueTask<TResponse> GetAsync<TResponse>(
        string relativeUri,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken cancellationToken
    );

    ValueTask<TResponse> GetAsync<TResponse>(
        string relativeUri,
        string mediaType,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken cancellationToken
    );

    ValueTask<string> GetTextAsync(string relativeUri, string mediaType, CancellationToken cancellationToken);

    ValueTask<Uri> GetRedirectLocationAsync(string relativeUri, CancellationToken cancellationToken);

    ValueTask<TResponse> PostAsync<TRequest, TResponse>(
        string relativeUri,
        TRequest body,
        JsonTypeInfo<TRequest> requestTypeInfo,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken cancellationToken
    );

    // For an endpoint that answers with no content, such as 204, whose body is never read
    ValueTask PostAsync<TRequest>(
        string relativeUri,
        TRequest body,
        JsonTypeInfo<TRequest> requestTypeInfo,
        CancellationToken cancellationToken
    );

    // For an endpoint that takes no body and answers with no content, such as 204, whose body is never read
    ValueTask PatchAsync(string relativeUri, CancellationToken cancellationToken);

    ValueTask<TResponse> PatchAsync<TRequest, TResponse>(
        string relativeUri,
        TRequest body,
        JsonTypeInfo<TRequest> requestTypeInfo,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken cancellationToken
    );

    // For an endpoint that answers with no content, such as 204, whose body is never read
    ValueTask DeleteAsync(string relativeUri, CancellationToken cancellationToken);

    ValueTask<TResponse> DeleteAsync<TResponse>(
        string relativeUri,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken cancellationToken
    );

    ValueTask<IReadOnlyList<TItem>> GetAllPagesAsync<TItem>(
        string relativeUri,
        JsonTypeInfo<TItem[]> pageTypeInfo,
        CancellationToken cancellationToken
    );

    ValueTask<IReadOnlyList<TItem>> GetAllPagesAsync<TPage, TItem>(
        string relativeUri,
        JsonTypeInfo<TPage> pageTypeInfo,
        Func<TPage, IReadOnlyList<TItem>?> items,
        CancellationToken cancellationToken
    );
}
