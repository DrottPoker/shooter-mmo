using System.Globalization;
using System.Net;
using System.Text.Json;
using Mmorpg.Server.Common.Contracts;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.GameService.Accounts.Calls;

// Why a call has no answer that counts. Code is the one that the other side gave, if it gave any.
// HasFailed says that the other side is there and failed at this one call. It answers 503 instead
// while it cannot work at all.
public sealed record CallFailure(string Message, string? Code = null, Exception? Cause = null, bool HasFailed = false);

// The calling end of the calls. Whatever goes wrong, a lost connection, a timeout, a refusal, or an
// answer that cannot be read, means the same to the caller: nobody knows whether the other side did
// what it was asked. The exception that says so is the caller's own, because each side has one.
public sealed class ServiceCaller(
    HttpClient http,
    string groupId,
    string secret,
    Func<CallFailure, Exception> unavailable,
    ILogger<ServiceCaller> logger)
{
    internal async Task<TAnswer> CallAsync<TRequest, TAnswer>(
        ServiceCall<TRequest, TAnswer> call,
        TRequest body,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(call.TimeLimit);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, call.Path)
            {
                Content = JsonContent.Create(body, options: ServiceCalls.Json)
            };
            request.Headers.Add(ShardGroupAuthentication.GroupIdHeader, groupId);
            request.Headers.Add(ShardGroupAuthentication.SecretHeader, secret);
            request.Headers.Add(
                ServiceCalls.VersionHeader,
                ServiceCalls.Version.ToString(CultureInfo.InvariantCulture));
            request.SetRepeatRule(call.Rule);
            using var response = await http.SendAsync(request, limit.Token);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                var code = await ReadCodeAsync(response, limit.Token);
                throw Failed(new CallFailure(
                    $"{call.Path} was answered with {(int)response.StatusCode} {code ?? "and no code"}.",
                    code,
                    HasFailed: response.StatusCode == HttpStatusCode.InternalServerError));
            }

            var answer = await response.Content.ReadFromJsonAsync<ServiceAnswer<TAnswer>>(ServiceCalls.Json, limit.Token);
            if (answer?.Version != ServiceCalls.Version)
            {
                throw Failed(new CallFailure(
                    $"{call.Path} was answered in another contract version.",
                    ServiceContract.MismatchCode));
            }

            return answer.Value is not null || call.MayAnswerNone
                ? answer.Value!
                : throw Failed(new CallFailure($"{call.Path} was answered without a value."));
        }
        // ReadFromJsonAsync throws InvalidOperationException for an encoding that it does not know.
        catch (Exception exception) when (
            exception is HttpRequestException or IOException or JsonException or InvalidOperationException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw Failed(new CallFailure($"{call.Path} got no answer.", Cause: exception));
        }
    }

    // The exception may reach a player, so what it does not say is in the log.
    private Exception Failed(CallFailure failure)
    {
        logger.LogWarning(failure.Cause, "A call for Shard Group {GroupId} failed: {Failure}", groupId, failure.Message);
        return unavailable(failure);
    }

    // The code of a Problem Details body. A proxy between the services answers with something else.
    private static async Task<string?> ReadCodeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return problem.RootElement.ValueKind == JsonValueKind.Object
                && problem.RootElement.TryGetProperty("code", out var code)
                && code.ValueKind == JsonValueKind.String
                    ? code.GetString()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
