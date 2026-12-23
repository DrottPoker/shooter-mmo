namespace Mmorpg.Client.Networking
{
    // Decides when the client itself asks GameService whether the account session still holds. The
    // worker ends the World connection and SocialService the social one when the account session
    // ends, so the client asks only after neither has been alive for a whole interval.
    public sealed class AccountSessionCheck
    {
        private readonly float interval;
        private float quietSince;

        public AccountSessionCheck(float intervalSeconds)
        {
            interval = intervalSeconds;
        }

        // Counts the time without a connection, and starts it over with every check that is due.
        public bool IsDue(float now, bool isSignedIn, bool isConnectionAlive)
        {
            if (!isSignedIn || isConnectionAlive)
            {
                quietSince = now;
                return false;
            }

            if (now - quietSince < interval)
            {
                return false;
            }

            quietSince = now;
            return true;
        }
    }
}
