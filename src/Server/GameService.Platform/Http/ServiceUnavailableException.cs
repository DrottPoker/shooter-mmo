namespace Mmorpg.GameService.Platform.Http;

// The service cannot answer right now, whoever asks, and the same request can succeed later. The
// API answers 503 with the code.
public sealed class ServiceUnavailableException : Exception
{
    public ServiceUnavailableException()
        : this("The service is temporarily unavailable.")
    {
    }

    public ServiceUnavailableException(string message)
        : base(message)
    {
    }

    public ServiceUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ServiceUnavailableException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public string Code { get; } = "service_unavailable";
}
