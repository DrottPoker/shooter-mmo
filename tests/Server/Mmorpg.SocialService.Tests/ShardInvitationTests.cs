using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.SocialService.Tests;

public sealed class ShardInvitationTests
{
    private sealed class Sessions(SocialAccount source, SocialAccount other, NpgsqlDataSource db) : HttpMessageHandler
    {
        // An answered offer stays closed in the database, whatever an instance remembers.
        public async Task ReopenAsync(Guid offer)
        {
            await using var command = db.CreateCommand("update shard_offers set open = true where id = $1");
            command.Parameters.AddWithValue(offer);
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        public SocialAccount Source { get; set; } = source;
        public SocialAccount Recipient { get; set; } = other;
        public bool Available { get; set; } = true;
        public int Checks { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            // No placement, capacity, reservation or ticket call belongs in this flow.
            Assert.Equal("/sessions", request.RequestUri!.AbsolutePath);
            var body = await request.Content!.ReadFromJsonAsync<SocialSessions>(ct);
            Assert.Equal([Source.SessionId, Recipient.SessionId], body!.Sessions);
            Checks++;
            return new HttpResponseMessage(Available ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable)
            {
                Content = JsonContent.Create(new[] { Source, Recipient })
            };
        }
    }

    [PostgresIntegrationFact]
    public async Task OnlyTheRecipientCanAcceptOnceAndTheDestinationComesFromTheConfirmedSession()
    {
        await RunAsync(async (hub, sessions, source, other, friendship) =>
        {
            using var reader = new SocialFrameReader();
            await hub.Send(other, reader, default)!;
            var input = new Intent("inviteShard", "fake-shard", friendship);
            await hub.HandleAsync(source, input, default);
            var invitation = Assert.Single(other.Offers).Value;
            await hub.HandleAsync(source, input, default);
            Assert.Single(other.Offers);
            await hub.Send(other, reader, default)!;
            var row = Assert.Single(reader.Last.GetProperty("rows").EnumerateArray());
            Assert.Equal("shardInvite", row.GetProperty("kind").GetString());
            Assert.Equal("north", row.GetProperty("shardId").GetString());
            Assert.Equal("Arena", row.GetProperty("shard").GetString());
            Assert.DoesNotContain(source.Id.ToString(), reader.Last.ToString());
            var accept = new Intent("acceptShard", "fake-shard", invitation.Id);
            await hub.HandleAsync(source, accept, default);
            Assert.Null(source.Accepted);
            await hub.HandleAsync(other, accept, default);
            Assert.Empty(other.Offers);
            await hub.Send(other, reader, default)!;
            Assert.Equal(invitation.Id, reader.Last.GetProperty("acceptedInvite").GetGuid());
            Assert.Equal(invitation.Id, reader.Last.GetProperty("removed")[0].GetGuid());
            await hub.HandleAsync(other, accept, default);
            await hub.Send(other, reader, default)!;
            Assert.Equal(JsonValueKind.Null, reader.Last.GetProperty("acceptedInvite").ValueKind);
            Assert.Equal(2, sessions.Checks);
        });
    }

    [PostgresIntegrationFact]
    public async Task APlayerAtCharacterSelectCanAcceptWithoutAnActiveWorld()
    {
        await RunAsync(async (hub, sessions, source, other, friendship) =>
        {
            sessions.Recipient = other.Account with { ShardId = null, Character = null, Shard = null };
            hub.Apply([other], [sessions.Recipient], Environment.TickCount64);
            await hub.HandleAsync(source, new("inviteShard", Id: friendship), default);
            var offer = Assert.Single(other.Offers).Value;
            await hub.HandleAsync(other, new("acceptShard", Id: offer.Id), default);
            Assert.Equal(offer, other.Accepted);
            Assert.Empty(other.Offers);
            Assert.Equal(2, sessions.Checks);
        });
    }

    [PostgresIntegrationFact]
    public async Task ReplacementConnectionInvalidatesTheOriginalInvitationEvenAtTheSameLocation()
    {
        await RunAsync(async (hub, sessions, source, other, friendship) =>
        {
            await hub.HandleAsync(source, new("inviteShard", Id: friendship), default);
            var offer = Assert.Single(other.Offers).Value;
            using var lifetime = new CancellationTokenSource();
            var replacement = await hub.AttachAsync(source.Account with { Generation = 2 },
                Environment.TickCount64, lifetime, 3);
            Assert.NotNull(replacement);
            await hub.HandleAsync(other, new("acceptShard", Id: offer.Id), default);
            Assert.Null(other.Accepted);
            Assert.Empty(other.Offers);
            Assert.Equal(1, sessions.Checks);
        });
    }

    [PostgresIntegrationFact]
    public async Task ExpiryDeclineAndAPrivacyChangeWhileQueuedWithdrawTheOffer()
    {
        await RunAsync(async (hub, sessions, source, other, friendship) =>
        {
            await hub.HandleAsync(source, new("inviteShard", Id: friendship), default);
            var offer = Assert.Single(other.Offers).Value;
            await hub.HandleAsync(other, new("declineShard", Id: offer.Id), default);
            Assert.Empty(other.Offers);
            other.Offers.Add(offer.Id, offer with { Expires = Environment.TickCount64 });
            hub.Due(Environment.TickCount64, 0);
            Assert.Empty(other.Offers);
            other.Offers.Add(offer.Id, offer);
            await hub.HandleAsync(other, new("acceptShard", Id: offer.Id), default);
            Assert.Null(other.Accepted);
            await sessions.ReopenAsync(offer.Id);
            other.Offers.Add(offer.Id, offer);
            await hub.HandleAsync(other, new("acceptShard", Id: offer.Id), default);
            Assert.NotNull(other.Accepted);
            await hub.HandleAsync(source, new("visibility", "invisible"), default);
            using var reader = new SocialFrameReader();
            await hub.Send(other, reader, default)!;
            Assert.Equal(JsonValueKind.Null, reader.Last.GetProperty("acceptedInvite").ValueKind);
            Assert.DoesNotContain("north", reader.Last.ToString());
            Assert.Equal(3, sessions.Checks);
        });
    }

    [PostgresIntegrationFact]
    public async Task ChangedLocationAndCommunicationFailureNeverConfirmAnOldOffer()
    {
        await RunAsync(async (hub, sessions, source, other, friendship) =>
        {
            await hub.HandleAsync(source, new("inviteShard", Id: friendship), default);
            var offer = Assert.Single(other.Offers).Value;
            sessions.Source = source.Account with { ShardId = "elsewhere" };
            await hub.HandleAsync(other, new("acceptShard", Id: offer.Id), default);
            Assert.Null(other.Accepted);
            Assert.Empty(other.Offers);
            await sessions.ReopenAsync(offer.Id);
            other.Offers.Add(offer.Id, offer);
            sessions.Available = false;
            await hub.HandleAsync(other, new("acceptShard", Id: offer.Id), default);
            Assert.Null(other.Accepted);
            Assert.Equal(3, sessions.Checks);
            Assert.False(other.Closed);
        });
    }

    [PostgresIntegrationFact]
    public async Task SameShardHiddenUnknownAndBlockedFriendsCannotInvite()
    {
        await RunAsync(async (hub, sessions, source, other, friendship) =>
        {
            var invite = new Intent("inviteShard", Id: friendship);
            var account = other.Account;
            hub.Apply([other], [account with { ShardId = "north" }], Environment.TickCount64);
            await hub.HandleAsync(source, invite, default);
            hub.Apply([other], null, Environment.TickCount64);
            await hub.HandleAsync(source, invite, default);
            hub.Apply([other], [account], Environment.TickCount64);
            await hub.HandleAsync(other, new("visibility", "invisible"), default);
            await hub.HandleAsync(source, invite, default);
            Assert.Empty(other.Offers);
            Assert.Equal(0, sessions.Checks);
            await hub.HandleAsync(other, new("visibility", "visible"), default);
            await hub.HandleAsync(source, invite, default);
            var offer = Assert.Single(other.Offers).Value;
            await hub.HandleAsync(other, new("block", Id: friendship), default);
            await hub.HandleAsync(other, new("acceptShard", Id: offer.Id), default);
            Assert.Null(other.Accepted);
            Assert.Empty(other.Offers);
            Assert.Equal(1, sessions.Checks);
        });
    }

    private static async Task RunAsync(Func<SocialHub, Sessions, SocialPeer, SocialPeer, Guid, Task> test)
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(PrivateMessageTests.Template);
        await using var db = NpgsqlDataSource.Create(SocialStore.Connect(lease.ConnectionString));
        var store = new SocialStore(db);
        var source = new SocialAccount(Guid.NewGuid(), Guid.NewGuid(), ["Ash"], "Ash", "Arena", null, 1)
        { ShardId = "north" };
        var other = new SocialAccount(Guid.NewGuid(), Guid.NewGuid(), ["Bee"], "Bee", "Arena", null, 1)
        { ShardId = "south" };
        var friendship = await PrivateMessageTests.BefriendAsync(store, source.AccountId, other.AccountId);
        using var sessions = new Sessions(source, other, db);
        using var http = new HttpClient(sessions) { BaseAddress = new Uri("http://localhost") };
        var hub = new SocialHub(store, new DirectoryGateway(http));
        using var a = new CancellationTokenSource();
        using var b = new CancellationTokenSource();
        var sender = await hub.AttachAsync(source, Environment.TickCount64, a, 3);
        var recipient = await hub.AttachAsync(other, Environment.TickCount64, b, 3);
        await test(hub, sessions, sender!, recipient!, friendship);
    }
}
