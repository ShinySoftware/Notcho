using System.Net;

namespace Notcho.Services;

/// <summary>
/// Claude's API turned a request down, or ended a streamed reply with an error. Its message is the one the Assistant
/// shows (the conversation's error, or Settings' "couldn't list the models"): the status, the API's own words, and
/// what support would ask for, as <c>401 invalid x-api-key (request_id: req_…, path: /v1/messages, type: authentication_error)</c>.
/// </summary>
public sealed class ClaudeApiException(string message, HttpStatusCode? statusCode, string? errorType, string? errorCode, string? requestId)
    : HttpRequestException(message, null, statusCode)
{
    /// <summary>The error's type, as <c>authentication_error</c> or <c>overloaded_error</c>; null when the body didn't say.</summary>
    public string? ErrorType { get; } = errorType;

    /// <summary>The one cause of several the type covers, as <c>enforced_spend_limit_reached</c>, when the API names it.</summary>
    public string? ErrorCode { get; } = errorCode;

    /// <summary>The request's id, which support asks for.</summary>
    public string? RequestId { get; } = requestId;

    /// <summary>The message for an error: the status (when there was one), the API's words, then the details it gave.</summary>
    internal static string Describe(int? status, string? apiMessage, string? body, string? errorCode, string? requestId, string? path, string? errorType)
    {
        var said = !String.IsNullOrWhiteSpace(apiMessage) ? apiMessage
            : !String.IsNullOrWhiteSpace(body) ? body
            : "status code (no body)";
        var head = status is { } code ? $"{code} {said}" : said;
        var details = new (string Name, string? Value)[]
            {
                ("error_code", errorCode),
                ("request_id", requestId),
                ("path", path),
                ("type", errorType)
            }
            .Where(d => !String.IsNullOrWhiteSpace(d.Value))
            .Select(d => $"{d.Name}: {d.Value}")
            .ToList();
        return details.Count == 0 ? head : $"{head} ({String.Join(", ", details)})";
    }

    /// <summary>The status an error in a stream would have had as a reply of its own, for a caller that tells them apart by status.</summary>
    internal static HttpStatusCode? StatusOf(string? errorType) => errorType switch
    {
        "invalid_request_error" => HttpStatusCode.BadRequest,
        "authentication_error" => HttpStatusCode.Unauthorized,
        "permission_error" => HttpStatusCode.Forbidden,
        "not_found_error" => HttpStatusCode.NotFound,
        "request_too_large" => HttpStatusCode.RequestEntityTooLarge,
        "rate_limit_error" => HttpStatusCode.TooManyRequests,
        "api_error" => HttpStatusCode.InternalServerError,
        "timeout_error" => HttpStatusCode.GatewayTimeout,
        "overloaded_error" => (HttpStatusCode)529,
        _ => null
    };
}
