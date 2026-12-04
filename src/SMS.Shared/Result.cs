namespace SMS.Shared;

/// <summary>Outcome of an operation that can fail for expected business reasons. Error codes are stable keys the UI localizes.</summary>
public class Result
{
    protected Result(bool ok, string? errorCode, string? message)
    {
        IsSuccess = ok;
        ErrorCode = errorCode;
        Message = message;
    }

    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public string? ErrorCode { get; }
    public string? Message { get; }

    public static Result Success() => new(true, null, null);
    public static Result Failure(string errorCode, string? message = null) => new(false, errorCode, message);
}

public sealed class Result<T> : Result
{
    private Result(T? value, bool ok, string? errorCode, string? message) : base(ok, errorCode, message) => Value = value;

    public T? Value { get; }

    public static Result<T> Success(T value) => new(value, true, null, null);
    public new static Result<T> Failure(string errorCode, string? message = null) => new(default, false, errorCode, message);
}
