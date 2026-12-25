using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using Mmorpg.Tools.SimulationBotClient;

namespace Mmorpg.Tools.DeploySmokeTest;

// A player at character select who asks the directory for the characters and the Shards, and the
// group for the items of a character, all the time while the processes of both stop, are killed, and
// come back one at a time. Every question must be answered: the proxy sends one that a process cut
// off to the other, and the group asks the other process of the directory whose login it is. It prints
// ASKING once the first answers came, runs until the caller makes the stop file, and reports the
// failures and the longest wait.
public sealed class SteadyScenario(SmokeOptions options, StackApi api, SmokeReport report, TextWriter output)
{
    public const string AskingMarker = "ASKING";

    // Three questions a second stay inside the rate limits of one player.
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(350);

    // A player who waits this long for a list sees that something is wrong.
    private static readonly TimeSpan LongestAccepted = TimeSpan.FromSeconds(5);

    private const string PasswordAlphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await report.StepAsync("steady", () => AskAsync(cancellationToken));
    }

    private async Task AskAsync(CancellationToken cancellationToken)
    {
        var stopFile = options.StopFile
            ?? throw new SmokeException("steady needs --stop-file, which tells it that the caller is done.");
        var password = RandomNumberGenerator.GetString(PasswordAlphabet, 24);
        var account = await api.RegisterAsync(
            $"steady.{options.RunId}@example.test",
            $"steady{options.RunId}",
            password,
            cancellationToken);
        var character = await api.CreateCharacterAsync(account.SessionToken, $"Steady{options.RunId}", cancellationToken);
        var group = await api.FindGroupAsync(options.ShardId, cancellationToken);

        // With several groups the first join decides where a character lives, and nobody has its items before.
        await api.JoinAsync(account.SessionToken, options.ShardId, character.Id, cancellationToken);
        Uri[] questions =
        [
            ShardGroupAddress.At(api.DirectoryAddress, "/api/characters"),
            ShardGroupAddress.At(group, $"/api/characters/{character.Id:D}/item-state"),
            ShardGroupAddress.At(api.DirectoryAddress, "/api/shards")
        ];
        var deadline = Stopwatch.GetTimestamp() + (long)(options.Timeout.TotalSeconds * Stopwatch.Frequency);
        var asked = 0;
        var failures = new List<string>();
        var longest = TimeSpan.Zero;
        while (!File.Exists(stopFile) && Stopwatch.GetTimestamp() < deadline)
        {
            var question = questions[asked % questions.Length];
            var started = Stopwatch.GetTimestamp();
            var failure = await TryAsync(question, account.SessionToken, cancellationToken);
            var elapsed = Stopwatch.GetElapsedTime(started);
            longest = elapsed > longest ? elapsed : longest;
            asked++;
            if (failure is not null)
            {
                failures.Add($"{question.AbsolutePath} {failure} after {elapsed.TotalSeconds:0.0} s");
            }

            if (asked == questions.Length)
            {
                output.WriteLine(AskingMarker);
                output.Flush();
            }

            await Task.Delay(Interval, cancellationToken);
        }

        report.Check(
            "asked to the end",
            File.Exists(stopFile),
            $"the caller ended the questions, not the limit of {options.Timeout.TotalSeconds:0} s");
        report.Check(
            "every question answered",
            failures.Count == 0 && asked > questions.Length,
            failures.Count == 0
                ? $"{asked} questions, the longest wait {longest.TotalSeconds:0.00} s"
                : $"{failures.Count} of {asked} failed, the first: {failures[0]}");
        report.Check(
            "no long wait",
            longest < LongestAccepted,
            $"the longest wait was {longest.TotalSeconds:0.00} s, and {LongestAccepted.TotalSeconds:0} s is too long");
    }

    private async Task<string?> TryAsync(Uri question, string sessionToken, CancellationToken cancellationToken)
    {
        try
        {
            var response = await api.SendAsync(HttpMethod.Get, question, bearerToken: sessionToken, cancellationToken: cancellationToken);
            return response.Status == HttpStatusCode.OK
                ? null
                : $"answered {(int)response.Status}{(response.ProblemCode is null ? string.Empty : $" {response.ProblemCode}")}";
        }
        catch (Exception exception) when (exception is HttpRequestException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return $"got no answer ({exception.GetType().Name})";
        }
    }
}
