#if UNITY_EDITOR || UNITY_INCLUDE_TESTS || MMORPG_CROWD_BENCHMARK
using System;
using System.Collections;
using Mmorpg.Client.Api;
using Mmorpg.Client.Ui;
using UnityEngine;

namespace Mmorpg.Client.App
{
    // Shared by local live-stack tests and the standalone crowd benchmark.
    public static class LiveStackAccount
    {
        // Creates an account and a character, as the entry screens do.
        public static IEnumerator CreateAccountAndCharacter(
            ApiClient api,
            string baseUrl,
            string prefix,
            Action<AuthResponse, CharacterResponse> created,
            Action<LoginAccountRequest> credentials = null)
        {
            // A random name, so reruns against the same database never collide.
            var suffix = Guid.NewGuid().ToString("N").Substring(0, 12);
            var username = prefix.ToLowerInvariant() + "_" + suffix;
            AuthResponse account = null;
            ApiError error = null;
            yield return Register(
                api,
                baseUrl,
                new RegisterAccountRequest
                {
                    email = username + "@example.test",
                    username = username,
                    password = prefix.ToLowerInvariant() + "-" + suffix
                },
                value => account = value,
                value => error = value);
            ThrowOnError(error, "registering the account");

            CharacterAppearanceCatalogResponse appearanceCatalog = null;
            yield return api.GetCharacterAppearanceCatalog(baseUrl, account.sessionToken, value => appearanceCatalog = value, value => error = value);
            ThrowOnError(error, "reading what character creation offers");
            var look = new CharacterCreationLook(appearanceCatalog);
            CharacterResponse character = null;
            yield return api.CreateCharacter(
                baseUrl,
                account.sessionToken,
                new CreateCharacterRequest { name = prefix + " " + suffix.Substring(0, 10), appearance = look.ToRequest() },
                value => character = value,
                value => error = value);
            ThrowOnError(error, "creating the character");
            created(account, character);
            credentials?.Invoke(new LoginAccountRequest { login = username, password = prefix.ToLowerInvariant() + "-" + suffix });
        }

        // Registers an account and waits out DirectoryService's auth_busy as the login screen does: the
        // answer's Retry-After, then the request again, as AuthBusyRetry allows.
        public static IEnumerator Register(
            ApiClient api,
            string baseUrl,
            RegisterAccountRequest request,
            Action<AuthResponse> registered,
            Action<ApiError> failed)
        {
            var retry = new AuthBusyRetry();
            while (true)
            {
                AuthResponse account = null;
                ApiError error = null;
                yield return api.Register(baseUrl, request, value => account = value, value => error = value);
                if (error == null)
                {
                    registered(account);
                    yield break;
                }

                if (!retry.TrySchedule(error, Time.realtimeSinceStartupAsDouble))
                {
                    failed(error);
                    yield break;
                }

                yield return new WaitForSecondsRealtime(AuthBusyRetry.DelaySeconds(error));
                retry.BeginAttempt();
            }
        }

        private static void ThrowOnError(ApiError error, string what)
        {
            if (error != null)
            {
                throw new InvalidOperationException(what + " failed: " + error.ToDiagnostic());
            }
        }
    }
}
#endif
