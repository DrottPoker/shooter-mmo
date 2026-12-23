namespace Mmorpg.Server.Common.Networking;

// Sends each call to the process that the pool chooses, and to another one when that is safe:
//
//   - No connection: nothing was sent, so any call goes on to the next process.
//   - Cut off after it was sent: the process may have done the work and lost only the answer, so
//     only a call whose repeat rule allows it goes on, and only once.
//
// An answer is an answer, whatever its status, and so is the caller's own timeout: neither is
// repeated here. The caller can ask the request whether it was repeated, because the first process
// may still be at work when the second one answers. It sits right above the primary handler, below everything that adds headers.
public sealed class ServiceEndpointHandler(ServiceEndpointPool pool) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (pool.HasOneAddress)
        {
            return await base.SendAsync(request, cancellationToken);
        }

        pool.EnsureProbing();
        var path = request.RequestUri!.PathAndQuery;
        var rule = request.GetRepeatRule();
        var tried = new List<PooledEndpoint>(pool.Endpoints.Count);
        var endpoint = pool.Choose(tried)!;
        while (true)
        {
            tried.Add(endpoint);
            request.RequestUri = new Uri(endpoint.Address, path);
            bool wasSent;
            Exception failure;
            endpoint.BeginCall();
            try
            {
                return await SendToAsync(request, endpoint, rule, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested && LostTheCall(exception, out wasSent))
            {
                failure = exception;
            }
            finally
            {
                endpoint.EndCall();
            }

            if (!wasSent)
            {
                pool.CouldNotConnect(endpoint);
            }

            var next = wasSent && (request.WasRepeated() || rule == RepeatRule.Never) ? null : pool.Choose(tried);
            if (next is null)
            {
                throw failure as HttpRequestException
                    ?? new HttpRequestException(
                        wasSent ? HttpRequestError.ResponseEnded : HttpRequestError.ConnectionError,
                        "The service did not answer.",
                        failure);
            }

            if (wasSent)
            {
                request.MarkRepeated();
            }

            pool.RecordMove(endpoint, next, wasSent, rule);
            endpoint = next;
        }
    }

    // Reads the whole answer here, so a process that goes away in the middle of it is a cut-off
    // call as well. Only a call that may be repeated gives up on a process that went silent; any
    // other keeps waiting for its one answer until the caller's own timeout.
    private async Task<HttpResponseMessage> SendToAsync(
        HttpRequestMessage request,
        PooledEndpoint endpoint,
        RepeatRule rule,
        CancellationToken cancellationToken)
    {
        using var linked = rule == RepeatRule.Never
            ? null
            : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, endpoint.Silence);
        var token = linked?.Token ?? cancellationToken;
        var response = await base.SendAsync(request, token);
        try
        {
            await response.Content.LoadIntoBufferAsync(token);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    // Whether the exception means that this process lost the call, and whether it had been sent.
    private static bool LostTheCall(Exception exception, out bool wasSent)
    {
        wasSent = true;
        switch (exception)
        {
            case HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError }:
                wasSent = false;
                return true;
            case HttpRequestException or IOException:
                return true;
            // The caller did not cancel, so either the connection took too long, which carries a
            // TimeoutException, or the process went silent.
            case OperationCanceledException { InnerException: TimeoutException }:
                wasSent = false;
                return true;
            case OperationCanceledException:
                return true;
            default:
                return false;
        }
    }
}
