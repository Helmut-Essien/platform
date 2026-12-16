using System.Net;

namespace Platform.Client.Services;

public sealed record ApiResult<T>(
    T? Data,
    string? ErrorMessage,
    bool IsSuccess,
    IReadOnlyDictionary<string, string[]>? FieldErrors = null)
{
    /// <summary>HTTP status of a failed call (503 also stands for "server unreachable"); null on success.</summary>
    public HttpStatusCode? StatusCode { get; init; }

    /// <summary>Machine-readable <c>code</c> from the error body, when the API sends one.</summary>
    public string? ErrorCode { get; init; }

    public static ApiResult<T> Ok(T data) => new(data, null, true);

    public static ApiResult<T> Fail(
        string? message,
        IReadOnlyDictionary<string, string[]>? fieldErrors = null) =>
        new(default, message, false, fieldErrors);
}
