using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Mmorpg.GameService.Accounts.Calls;

namespace Mmorpg.GameService.Testing;

internal enum LineFault
{
    None,

    // The other side never hears of the call.
    LosesTheRequest,

    // The other side did what it was asked and the caller never hears that it did.
    LosesTheAnswer,

    // The other side fails at the call and says so.
    Fails,

    // The other side takes the call and never answers, so it ends when the caller gives up.
    Hangs
}

// One call as it went over a line. A test sends it again as a repeated or a late request.
internal sealed record LineCall(string Method, object?[] Arguments, Func<Task> SendAgainAsync);

// The network between the directory and a Shard Group in one direction, as a test sees it. It sits
// above the real client, and the test chooses what gets through. It copies every argument, so a
// call that is sent again carries what it carried the first time. A lost call fails as the client
// of that direction says it.
internal sealed class ServiceLine(Func<CallFailure, Exception> unavailable)
{
    private readonly ConcurrentQueue<LineCall> calls = new();

    // What happens to every call from now on.
    public LineFault Fault { get; set; }

    // What happens to one call, before Fault is asked. Null leaves the call to Fault.
    public Func<LineCall, LineFault?>? Choose { get; set; }

    // Runs after the call was sent and before it arrives, so something else can come first.
    public Func<LineCall, Task>? OnTheWay { get; set; }

    // Every call that was sent, whether it arrived or not.
    public IReadOnlyList<LineCall> Calls => [.. calls];

    public IReadOnlyList<LineCall> CallsOf(string method) => [.. calls.Where(call => call.Method == method)];

    // The caller's end of the line. The service is looked up for each call, because the two sides
    // are built after each other.
    public T Connect<T>(Func<T> service)
        where T : class
    {
        var proxy = DispatchProxy.Create<T, LineProxy<T>>();
        ((LineProxy<T>)(object)proxy).Join(this, service);
        return proxy;
    }

    private async Task<TAnswer> SendAsync<TAnswer>(MethodInfo method, object service, object?[] arguments)
    {
        var sent = Copy(method, arguments);
        var call = new LineCall(method.Name, sent, () => CallAsync<TAnswer>(method, service, Copy(method, sent)));
        calls.Enqueue(call);
        var fault = Choose?.Invoke(call) ?? Fault;
        if (fault == LineFault.LosesTheRequest)
        {
            throw unavailable(new CallFailure("The test lost the request."));
        }

        if (fault == LineFault.Fails)
        {
            throw unavailable(new CallFailure("The test let the call fail.", HasFailed: true));
        }

        if (fault == LineFault.Hangs)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, arguments.OfType<CancellationToken>().Single());
        }

        if (OnTheWay is { } onTheWay)
        {
            await onTheWay(call);
        }

        var answer = await CallAsync<TAnswer>(method, service, sent);
        return fault == LineFault.LosesTheAnswer
            ? throw unavailable(new CallFailure("The test lost the answer."))
            : Copy(answer);
    }

    private static async Task<TAnswer> CallAsync<TAnswer>(MethodInfo method, object service, object?[] arguments)
    {
        var call = (Task)method.Invoke(service, BindingFlags.DoNotWrapExceptions, null, arguments, null)!;
        await call;
        return call is Task<TAnswer> answered ? answered.Result : default!;
    }

    private static object?[] Copy(MethodInfo method, object?[] arguments)
    {
        return method.GetParameters()
            .Select((parameter, index) => parameter.ParameterType == typeof(CancellationToken)
                ? arguments[index]
                : JsonSerializer.Deserialize(
                    JsonSerializer.SerializeToUtf8Bytes(arguments[index], parameter.ParameterType),
                    parameter.ParameterType))
            .ToArray();
    }

    private static T Copy<T>(T value)
    {
        return JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value))!;
    }

    // Public because DispatchProxy derives from it.
    public class LineProxy<T> : DispatchProxy
        where T : class
    {
        private static readonly MethodInfo Send = typeof(ServiceLine).GetMethod(
            nameof(SendAsync),
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        private ServiceLine line = null!;
        private Func<T> service = null!;

        internal void Join(ServiceLine joined, Func<T> target)
        {
            line = joined;
            service = target;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var answer = targetMethod!.ReturnType;
            if (!typeof(Task).IsAssignableFrom(answer))
            {
                throw new NotSupportedException($"{typeof(T).Name}.{targetMethod.Name} is no asynchronous call.");
            }

            var answerType = answer.IsGenericType ? answer.GetGenericArguments()[0] : typeof(object);
            return Send.MakeGenericMethod(answerType).Invoke(line, [targetMethod, service(), args ?? []]);
        }
    }
}
