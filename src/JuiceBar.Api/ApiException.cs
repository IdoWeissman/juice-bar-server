namespace JuiceBar.Api;

/// <summary>A rule broken by the request. Turned into a JSON error by the handler in Program.cs.</summary>
public sealed class ApiException(int status, string code, string message, string? field = null) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public string? Field { get; } = field;

    public static ApiException Invalid(string message, string? field = null) =>
        new(StatusCodes.Status400BadRequest, "invalid", message, field);
}

public sealed record ApiError(string Code, string Message, string? Field);
