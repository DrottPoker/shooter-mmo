namespace Mmorpg.Server.Common.Networking;

// Sends each call to the process that the pool chooses, and to another one when that is safe:
//
//   - No connection: nothing was sent, so any call goes on to the next process. When every process
//     had its turn and one of them was only slow to open a connection, the call starts over, until
//     the caller gives up as it would with one address: a pause of all of them fails nobody.
//   - Cut off after it was sent: the process may have done the work and lost only the answer, so
//     only a call whose repeat rule allows it goes on, and only once.
//
// An answer is an answer, whatever its status, and so is the caller's own timeout: neither is
// repeated here. The caller can ask the request whether it was repeated, because the first process
// may still be at work when the second one answers. It sits right above the primary handler, below
// everything that adds headers.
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
        var oneWasSlow = false;
        while (true)
        {
            tried.Add(endpoint);
            request.RequestUri = new Uri(endpoint.Address, path);
            Loss loss;
            Exception failure;
            endpoint.BeginCall();
            try
            {
                var response = await SendToAsync(request, endpoint, MayBeRepeated(request, rule), cancellationToken);
                endpoint.Answered();
                return response;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested && LostTheCall(exception, out loss))
            {
                failure = exception;
            }
            finally
            {
                endpoint.EndCall();
            }

            // A process that is only slow may just be busy, which is for a probe to judge: a call
            // that condemned it would send everybody to the other one.
            if (failure is not OperationCanceledException)
            {
                pool.LostConnection(endpoint);
            }

            var wasSent = loss == Loss.CutOff;
            // A round that starts over took at least one connect timeout, so it never spins.
            oneWasSlow |= loss == Loss.SlowConnection;
            var mayGoOn = !wasSent || MayBeRepeated(request, rule);
            var next = mayGoOn ? pool.Choose(tried) : null;
            if (next is null && mayGoOn && oneWasSlow)
            {
                tried.Clear();
                oneWasSlow = false;
                next = pool.Choose(tried);
            }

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

    private static bool MayBeRepeated(HttpRequestMessage request, RepeatRule rule)
    {
        return rule != RepeatRule.Never && !request.WasRepeated();
    }

    // Reads the whole answer here, so a process that goes away in the middle of it is a cut-off
    // call as well. Only a call that may still be repeated gives up on a process that went silent;
    // any other keeps waiting for its one answer until the caller's own timeout.
    private async Task<HttpResponseMessage> SendToAsync(
        HttpRequestMessage request,
        PooledEndpoint endpoint,
        bool leavesASilentProcess,
        CancellationToken cancellationToken)
    {
        using var linked = leavesASilentProcess
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, endpoint.Silence)
            : null;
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

    // How a process lost a call.
    private enum Loss
    {
        // It refused the connection, or its name or certificate did not hold.
        NoConnection,

        // No connection within ServiceEndpointPool.ConnectTimeout.
        SlowConnection,

        // The call had been sent.
        CutOff
    }

    // Whether the exception means that this process lost the call, and how.
    private static bool LostTheCall(Exception exception, out Loss loss)
    {
        loss = Loss.CutOff;
        switch (exception)
        {
            case HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError }:
                loss = Loss.NoConnection;
                return true;
            case HttpRequestException or IOException:
                return true;
            // The caller did not cancel, so either the connection took too long, which carries a
            // TimeoutException, or the process went silent.
            case OperationCanceledException { InnerException: TimeoutException }:
                loss = Loss.SlowConnection;
                return true;
            case OperationCanceledException:
                return true;
            default:
                return false;
        }
    }
}
