namespace Mmorpg.Client.Networking
{
    // One user's choice of destination across a scene change. It carries no ticket.
    public sealed class ShardVisit
    {
        public string OfferId { get; }
        public string ShardId { get; }
        public string CharacterId { get; }
        public string WorldSession { get; }

        public ShardVisit(SocialRow offer, string characterId, string worldSession)
        {
            OfferId = offer.id;
            ShardId = offer.shardId;
            CharacterId = characterId;
            WorldSession = worldSession;
        }

        public bool Matches(string offerId, string characterId, string worldSession) =>
            !string.IsNullOrEmpty(ShardId) && !string.IsNullOrEmpty(CharacterId) && !string.IsNullOrEmpty(OfferId) &&
            OfferId == offerId && CharacterId == characterId && WorldSession == worldSession;
    }
}
