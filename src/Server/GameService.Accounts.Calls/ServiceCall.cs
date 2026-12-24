using System.Text.Json;
using System.Text.Json.Serialization;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.GameService.Accounts.Calls;

// One call between DirectoryService and a Shard Group. Both ends use the same definition, so the
// path, the shapes and the repeat rule cannot differ between them. Contract and Method name the
// interface method that the call carries.
internal abstract record ServiceCall(string Root, string Contract, string Method, RepeatRule Rule)
{
    // Longer than ServiceEndpointPool.ConnectTimeout, so a call that finds no connection to one
    // process still reaches another. A caller with less time gives up earlier by itself.
    public TimeSpan TimeLimit { get; init; } = TimeSpan.FromSeconds(10);

    // "None" is an answer of this call. From any other it means that something is wrong.
    public bool MayAnswerNone { get; init; }

    public string Path => $"{Root}/{Contract}/{Method}";
}

internal sealed record ServiceCall<TRequest, TAnswer>(string Root, string Contract, string Method, RepeatRule Rule)
    : ServiceCall(Root, Contract, Method, Rule);

// The body of every answer. It names both the version and the value, also when there is none, so a
// body that is empty or comes from something else is never read as "there is none".
internal sealed record ServiceAnswer<T>([property: JsonRequired] int Version, [property: JsonRequired] T? Value);

// The value of a call that answers only that it was done, and the request of one that asks for
// nothing in particular. A call that is not Read needs a body.
internal sealed record Nothing
{
    public static readonly Nothing Value = new();
}

internal static class ServiceCalls
{
    // The version of the calls in both directions. Bump it by the rules of ServiceContract, which
    // is the version between a worker and GameService.
    public const int Version = 1;

    public const string VersionHeader = "X-Directory-Contract";

    public const string GroupRoot = "/internal/group";
    public const string DirectoryRoot = "/internal/directory";

    public static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;
}
