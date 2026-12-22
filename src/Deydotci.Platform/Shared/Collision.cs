using JasperFx;
using JasperFx.Events;
using Marten.Exceptions;
using Npgsql;

namespace Deydotci.Platform.Shared;

/// <summary>
/// Recognises a write that lost a race with a concurrent write of the same document or stream, or
/// of a value that a unique index allows once. Marten wraps several
/// such failures from one transaction in an <see cref="AggregateException"/>.
/// </summary>
public static class Collision
{
    public static bool Is(Exception ex) => ex switch
    {
        ConcurrencyException or ExistingStreamIdCollisionException or DocumentAlreadyExistsException => true,
        MartenCommandException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } } => true,
        AggregateException aggregate => aggregate.InnerExceptions.All(Is),
        _ => false,
    };
}
