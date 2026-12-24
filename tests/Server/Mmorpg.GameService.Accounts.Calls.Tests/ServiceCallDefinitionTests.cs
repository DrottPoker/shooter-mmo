using System.Reflection;
using System.Runtime.CompilerServices;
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

        foreach (var contract in CallTestHost.GroupContracts.Concat(CallTestHost.DirectoryContracts))
        {
            object client = CallTestHost.GroupContracts.Contains(contract) ? group : directory;
            foreach (var method in contract.GetMethods())
            {
                host.Received.Clear();
                await (Task)method.Invoke(client, method.GetParameters().Select(ArgumentFor).ToArray())!;

                var received = Assert.Single(host.Received);
                Assert.Equal($"{contract.Name}.{method.Name}", $"{received.Method.DeclaringType!.Name}.{received.Method.Name}");
            }
        }
    }

    private static object? ArgumentFor(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        if (type == typeof(string))
        {
            return CallTestHost.GroupId;
        }

        if (type.IsValueType)
        {
            return Activator.CreateInstance(type);
        }

        return type.IsInterface
            ? Array.CreateInstance(type.GetGenericArguments()[0], 0)
            : RuntimeHelpers.GetUninitializedObject(type);
    }

    private static IEnumerable<ServiceCall> AllCalls()
    {
        return CallsOf(typeof(GroupCalls)).Concat(CallsOf(typeof(DirectoryCalls)));
    }

    private static IEnumerable<ServiceCall> CallsOf(Type definitions)
    {
        return definitions.GetFields(BindingFlags.Public | BindingFlags.Static).Select(field => (ServiceCall)field.GetValue(null)!);
    }
}
