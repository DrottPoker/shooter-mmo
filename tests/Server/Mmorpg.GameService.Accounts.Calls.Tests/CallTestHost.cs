using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Accounts.Calls.Tests;

// Both sides of the seam behind a real socket, with a stand-in for each contract. The stand-ins
// keep what reached them and answer with what the test says, or with the least that the contract
// allows: none where it may be none, and otherwise something empty.
internal sealed class CallTestHost : IAsyncDisposable
{
    public const string GroupId = "group-1";
    public const string Secret = "a-secret-of-a-test-that-is-long-enough";

    public static readonly Type[] GroupContracts =
        [typeof(IGroupPlays), typeof(IGroupNotes), typeof(IGroupCharacters), typeof(IGroupMoves), typeof(IGroupItems), typeof(IGroupShards)];

    public static readonly Type[] DirectoryContracts =
        [typeof(IAccountDirectory), typeof(IAccountLogins), typeof(IDirectoryNotes), typeof(IDirectoryPlays), typeof(IDirectoryShards)];

    private readonly WebApplication application;
    private readonly List<HttpClient> clients = [];

    private CallTestHost(WebApplication application, ConcurrentQueue<(MethodInfo Method, object?[] Arguments)> received)
    {
        this.application = application;
        Received = received;
    }

    public ConcurrentQueue<(MethodInfo Method, object?[] Arguments)> Received { get; }

    // What a method of a stand-in does, by its name.
    public ConcurrentDictionary<string, Func<object?[], Task>> Answers { get; } = new(StringComparer.Ordinal);

    public Uri Address => new(application.Services.GetRequiredService<IServer>()
        .Features.Get<IServerAddressesFeature>()!.Addresses.Single());

    public IReadOnlyList<Microsoft.AspNetCore.Http.Endpoint> Endpoints =>
        application.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>().Endpoints;

    public static async Task<CallTestHost> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddApiProblemDetails();
        builder.Services.AddShardGroupAuthentication(new ShardGroupSecrets([new(GroupId, Secret)]));

        var received = new ConcurrentQueue<(MethodInfo, object?[])>();
        CallTestHost host = null!;
        foreach (var contract in GroupContracts.Concat(DirectoryContracts))
        {
            builder.Services.AddSingleton(contract, StandIn.Of(contract, (method, arguments) =>
            {
                received.Enqueue((method, arguments));
                return host.Answers.TryGetValue(method.Name, out var answer) ? answer(arguments) : null;
            }));
        }

        var application = builder.Build();
        application.UseApiPipeline();
        application.UseAuthentication();
        application.UseAuthorization();
        application.MapGroupCalls();
        application.MapDirectoryCalls();
        host = new CallTestHost(application, received);
        await application.StartAsync();
        return host;
    }

    public GroupClient CreateGroupClient(string groupId = GroupId, string secret = Secret, HttpMessageHandler? handler = null)
    {
        return new GroupClient(CreateCaller(groupId, secret, GroupClient.Unavailable, handler));
    }

    public DirectoryClient CreateDirectoryClient(HttpMessageHandler? handler = null)
    {
        return new DirectoryClient(CreateCaller(GroupId, Secret, DirectoryClient.Unavailable, handler), GroupId);
    }

    // Whether the answer of a contract's method may be null.
    public static bool MayAnswerNone(MethodInfo method)
    {
        return new NullabilityInfoContext().Create(method.ReturnParameter).GenericTypeArguments
            is [{ ReadState: NullabilityState.Nullable }];
    }

    // Something that a method can take or give: empty, but never null.
    public static object EmptyOf(Type type)
    {
        if (type.IsValueType)
        {
            return Activator.CreateInstance(type)!;
        }

        if (!type.IsInterface)
        {
            return RuntimeHelpers.GetUninitializedObject(type);
        }

        var elements = type.GetGenericArguments();
        return elements.Length == 1
            ? Array.CreateInstance(elements[0], 0)
            : Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(elements))!;
    }

    public async ValueTask DisposeAsync()
    {
        clients.ForEach(client => client.Dispose());
        await application.DisposeAsync();
    }

    private ServiceCaller CreateCaller(
        string groupId,
        string secret,
        Func<CallFailure, Exception> unavailable,
        HttpMessageHandler? handler)
    {
        var client = new HttpClient(handler ?? new SocketsHttpHandler()) { BaseAddress = Address };
        clients.Add(client);
        return new ServiceCaller(client, groupId, secret, unavailable, NullLogger<ServiceCaller>.Instance);
    }

    // Public because DispatchProxy derives from it.
    public class StandIn : DispatchProxy
    {
        private Func<MethodInfo, object?[], Task?> answer = null!;

        public static object Of(Type contract, Func<MethodInfo, object?[], Task?> answer)
        {
            var proxy = Create(contract, typeof(StandIn));
            ((StandIn)proxy).answer = answer;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            return answer(targetMethod!, args ?? []) ?? DefaultOf(targetMethod!);
        }

        private static Task DefaultOf(MethodInfo method)
        {
            var task = method.ReturnType;
            return task.IsGenericType
                ? (Task)typeof(Task).GetMethod(nameof(Task.FromResult))!
                    .MakeGenericMethod(task.GetGenericArguments()[0])
                    .Invoke(null, [MayAnswerNone(method) ? null : EmptyOf(task.GetGenericArguments()[0])])!
                : Task.CompletedTask;
        }
    }
}
