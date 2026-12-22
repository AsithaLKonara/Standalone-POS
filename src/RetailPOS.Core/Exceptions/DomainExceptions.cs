namespace RetailPOS.Core.Exceptions;

public class DomainException : Exception
{
    public DomainException(string message) : base(message) { }
    public DomainException(string message, Exception innerException) : base(message, innerException) { }
}

public class ValidationException : DomainException
{
    public IReadOnlyList<string> Errors { get; }

    public ValidationException(string message) : base(message)
    {
        Errors = new[] { message };
    }

    public ValidationException(IEnumerable<string> errors)
        : base(string.Join("; ", errors))
    {
        Errors = errors.ToList();
    }
}

public class EntityNotFoundException : DomainException
{
    public EntityNotFoundException(string entityName, object key)
        : base($"{entityName} '{key}' was not found.") { }
}

public class DuplicateKeyException : DomainException
{
    public DuplicateKeyException(string message) : base(message) { }
    public DuplicateKeyException(string message, Exception innerException) : base(message, innerException) { }
}

public class InsufficientStockException : DomainException
{
    public long ProductId { get; }
    public long RequestedMilli { get; }
    public long AvailableMilli { get; }

    public InsufficientStockException(long productId, string productName, long requestedMilli, long availableMilli)
        : base($"Insufficient sellable stock for '{productName}'.")
    {
        ProductId = productId;
        RequestedMilli = requestedMilli;
        AvailableMilli = availableMilli;
    }
}

public class AuthenticationException : DomainException
{
    public AuthenticationException(string message) : base(message) { }
}
