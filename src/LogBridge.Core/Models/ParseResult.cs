namespace LogBridge.Core.Models;

/// <summary>
/// A generic result type for parsing operations, carrying either a parsed value or a list of errors.
/// </summary>
/// <typeparam name="T">The type of the parsed value.</typeparam>
public class ParseResult<T>
{
    public T? Value { get; }
    public bool IsSuccess { get; }
    public IReadOnlyList<string> Errors { get; }

    private ParseResult(T? value, bool isSuccess, IReadOnlyList<string> errors)
    {
        Value = value;
        IsSuccess = isSuccess;
        Errors = errors;
    }

    /// <summary>
    /// Creates a successful parse result with the given value.
    /// </summary>
    public static ParseResult<T> Success(T value)
        => new(value, true, Array.Empty<string>());

    /// <summary>
    /// Creates a failed parse result with the given error messages.
    /// </summary>
    public static ParseResult<T> Failure(IReadOnlyList<string> errors)
        => new(default, false, errors);

    /// <summary>
    /// Creates a failed parse result with a single error message.
    /// </summary>
    public static ParseResult<T> Failure(string error)
        => new(default, false, new[] { error });
}
