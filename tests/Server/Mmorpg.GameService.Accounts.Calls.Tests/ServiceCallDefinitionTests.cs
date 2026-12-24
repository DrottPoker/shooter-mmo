using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.GameService.Accounts.Calls.Tests;

public sealed class ServiceCallDefinitionTests
{
    // A method without a call would work in one process and fail between two.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryMethodOfTheContractsHasOneCall(bool ofGroup)
    {
        var contracts = ofGroup ? CallTestHost.GroupContracts : CallTestHost.DirectoryContracts;
        var methods = contracts.SelectMany(contract => contract.GetMethods().Select(method => $"{contract.Name}/{method.Name}"));
        var calls = CallsOf(ofGroup ? typeof(GroupCalls) : typeof(DirectoryCalls))
            .Select(call => $"{call.Contract}/{call.Method}");

        Assert.Equal(methods.Order(StringComparer.Ordinal), calls.Order(StringComparer.Ordinal));
    }

    // A repeated join could leave a second ticket behind, and every other call is safe to repeat.
    [Fact]
    public void OnlyAJoinIsNeverRepeated()
    {
        var never = AllCalls().Where(call => call.Rule == RepeatRule.Never);

        Assert.Equal([GroupCalls.Join.Path], never.Select(call => call.Path));
    }

    // A null that the contract does not allow would reach a caller that never looks for it, and one
    // that it does allow must not count as a lost answer.
    [Fact]
    public void OnlyTheCallsWhoseContractSaysSoMayAnswerNone()
    {
        var contracts = CallTestHost.GroupContracts.Concat(CallTestHost.DirectoryContracts);
        var expected = contracts
            .SelectMany(contract => contract.GetMethods())
            .Where(CallTestHost.MayAnswerNone)
            .Select(method => $"{method.DeclaringType!.Name}/{method.Name}")
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(expected);
        Assert.Equal(expected, AllCalls()
            .Where(call => call.MayAnswerNone)
            .Select(call => $"{call.Contract}/{call.Method}")
            .Order(StringComparer.Ordinal));
    }

    // ServiceEndpointHandler reads the rule from the request, so one that is missing there would
    // repeat a join or never repeat a read.
    [Fact]
    public async Task EveryRequestCarriesTheRuleOfItsCall()
    {
        await using var host = await CallTestHost.StartAsync();
        var requests = new RecordingHandler();
        var group = host.CreateGroupClient(handler: requests);
        var directory = host.CreateDirectoryClient(requests);

        foreach (var (method, client) in Methods(group, directory))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => CallAsync(method, client, ArgumentsFor(method)));
        }

        Assert.Equal(
            AllCalls().Select(call => (call.Path, call.Rule)).OrderBy(call => call.Path, StringComparer.Ordinal),
            requests.Seen.OrderBy(call => call.Path, StringComparer.Ordinal));
    }

    [Fact]
    public void EveryCallOutlivesASlowConnectionToOneProcess()
    {
        Assert.All(AllCalls(), call => Assert.True(call.TimeLimit > ServiceEndpointPool.ConnectTimeout, call.Path));
    }

    [Fact]
    public async Task EveryCallHasARouteThatOnlyAShardGroupMayUse()
    {
        await using var host = await CallTestHost.StartAsync();
        var routes = host.Endpoints.OfType<RouteEndpoint>().ToArray();

        Assert.Equal(
            AllCalls().Select(call => call.Path).Order(StringComparer.Ordinal),
            routes.Select(route => route.RoutePattern.RawText!).Order(StringComparer.Ordinal));
        Assert.All(routes, route => Assert.Equal(
            ShardGroupAuthentication.Policy,
            Assert.Single(route.Metadata.GetOrderedMetadata<IAuthorizeData>()).Policy));
    }

    // Two calls with the same shapes, such as Seal and Cancel, are easy to mix up at either end.
    [Fact]
    public async Task EveryMethodReachesTheSameMethodOnTheOtherSide()
    {
        await using var host = await CallTestHost.StartAsync();
        var group = host.CreateGroupClient();
        var directory = host.CreateDirectoryClient();

        foreach (var (method, client) in Methods(group, directory))
        {
            var arguments = ArgumentsFor(method);
            host.Received.Clear();
            await CallAsync(method, client, arguments);

            var received = Assert.Single(host.Received);
            var name = $"{method.DeclaringType!.Name}.{method.Name}";
            Assert.Equal(name, $"{received.Method.DeclaringType!.Name}.{received.Method.Name}");
            Assert.Equal($"{name} {Describe(method, arguments)}", $"{name} {Describe(method, received.Arguments)}");
        }
    }

    private static IEnumerable<(MethodInfo Method, object Client)> Methods(GroupClient group, DirectoryClient directory)
    {
        return CallTestHost.GroupContracts.SelectMany(contract => contract.GetMethods()).Select(method => (method, (object)group))
            .Concat(CallTestHost.DirectoryContracts.SelectMany(contract => contract.GetMethods()).Select(method => (method, (object)directory)));
    }

    private static Task CallAsync(MethodInfo method, object client, object?[] arguments)
    {
        return (Task)method.Invoke(client, BindingFlags.DoNotWrapExceptions, null, arguments, null)!;
    }

    private static object?[] ArgumentsFor(MethodInfo method)
    {
        return method.GetParameters().Select(ArgumentFor).ToArray();
    }

    // Simple values differ, so two that change places are seen.
    private static object? ArgumentFor(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        return type switch
        {
            _ when type == typeof(string) => CallTestHost.GroupId,
            _ when type == typeof(Guid) => Guid.NewGuid(),
            _ when type == typeof(int) => Random.Shared.Next(1, int.MaxValue),
            _ when type == typeof(long) => Random.Shared.NextInt64(1, long.MaxValue),
            _ when type.IsInterface && type.GetGenericArguments() is [var element] && element == typeof(Guid) =>
                new[] { Guid.NewGuid(), Guid.NewGuid() },
            _ => CallTestHost.EmptyOf(type)
        };
    }

    private static string Describe(MethodInfo method, object?[] arguments)
    {
        return string.Join(", ", method.GetParameters()
            .Where(parameter => parameter.ParameterType != typeof(CancellationToken))
            .Select(parameter => JsonSerializer.Serialize(
                arguments[parameter.Position], parameter.ParameterType, ServiceCalls.Json)));
    }

    private static IEnumerable<ServiceCall> AllCalls()
    {
        return CallsOf(typeof(GroupCalls)).Concat(CallsOf(typeof(DirectoryCalls)));
    }

    private static IEnumerable<ServiceCall> CallsOf(Type definitions)
    {
        return definitions.GetFields(BindingFlags.Public | BindingFlags.Static).Select(field => (ServiceCall)field.GetValue(null)!);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<(string Path, RepeatRule Rule)> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen.Add((request.RequestUri!.AbsolutePath, request.GetRepeatRule()));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }
}
