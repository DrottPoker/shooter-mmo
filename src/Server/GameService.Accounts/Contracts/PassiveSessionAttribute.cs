namespace Mmorpg.GameService.Accounts.Contracts;

// Background reconnects authenticate without extending an idle session.
[AttributeUsage(AttributeTargets.Method)]
public sealed class PassiveSessionAttribute : Attribute;
