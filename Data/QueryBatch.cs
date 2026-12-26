using System.Collections.Concurrent;
using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SmartNutrition.Data;

/// <summary>
/// NFR-002: sends several independent EF Core reads to PostgreSQL in one message, so they cost one network round trip
/// instead of one each. The statements are the ones EF Core writes for the queries. They run in the order they were
/// added, on the context's own connection and transaction, so the same row-level security applies.
/// Read only: nothing is tracked. Other providers (in-memory tests) run the queries one after the other.
/// </summary>
public sealed class QueryBatch(ApplicationDbContext db)
{
    private static readonly ConcurrentDictionary<Type, (string[] Columns, Delegate Read)> EntityReaders = new();

    private readonly List<IPart> _parts = [];

    /// <summary>Adds a query for whole entities without included navigations.</summary>
    public Result<T> Add<T>(IQueryable<T> query)
        where T : class
    {
        var (columns, read) = EntityReaders.GetOrAdd(typeof(T), _ => CreateEntityReader<T>());
        var typed = (Func<DbDataReader, int[], T>)read;
        return Add(query, reader =>
        {
            var ordinals = Array.ConvertAll(columns, reader.GetOrdinal);
            return () => typed(reader, ordinals);
        });
    }

    /// <summary>Adds a query for plain values; <paramref name="read"/> takes them by position, in Select order.</summary>
    public Result<T> Add<T>(IQueryable<T> query, Func<DbDataReader, T> read) =>
        Add(query, reader => () => read(reader));

    private Result<T> Add<T>(IQueryable<T> query, Func<DbDataReader, Func<T>> open)
    {
        var part = new Result<T>(query, open);
        _parts.Add(part);
        return part;
    }

    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        if (_parts.Count == 0)
        {
            return;
        }

        if (!db.Database.IsNpgsql())
        {
            foreach (var part in _parts)
            {
                await part.LoadAsync(cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        await using var batch = new NpgsqlBatch();
        foreach (var part in _parts)
        {
            await using var command = (NpgsqlCommand)part.CreateCommand();
            batch.Connection ??= command.Connection;
            batch.Transaction ??= command.Transaction;
            var statement = new NpgsqlBatchCommand(command.CommandText);
            foreach (NpgsqlParameter parameter in command.Parameters)
            {
                statement.Parameters.Add(parameter.Clone());
            }

            batch.BatchCommands.Add(statement);
        }

        await using var reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        for (var index = 0; index < _parts.Count; index++)
        {
            if (index > 0 && !await reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The database answered fewer queries than were sent.");
            }

            await _parts[index].ReadAsync(reader, cancellationToken).ConfigureAwait(false);
        }
    }

    // Columns are found by name. A mapping this reader does not understand is refused instead of read wrongly.
    private (string[] Columns, Delegate Read) CreateEntityReader<T>()
        where T : class
    {
        var entity = db.Model.FindEntityType(typeof(T))
            ?? throw new NotSupportedException($"{typeof(T).Name} is not an entity.");
        var reader = Expression.Parameter(typeof(DbDataReader));
        var ordinals = Expression.Parameter(typeof(int[]));
        var columns = new List<string>();
        var bindings = new List<MemberBinding>();
        foreach (var property in entity.GetProperties())
        {
            if (property.PropertyInfo is not { CanWrite: true } member || property.GetTypeMapping().Converter is not null)
            {
                throw new NotSupportedException($"{typeof(T).Name}.{property.Name} cannot be read in a batch.");
            }

            var ordinal = Expression.ArrayIndex(ordinals, Expression.Constant(columns.Count));
            var stored = Nullable.GetUnderlyingType(member.PropertyType) ?? member.PropertyType;
            Expression value = Expression.Convert(
                Expression.Call(reader, nameof(DbDataReader.GetFieldValue), [stored], ordinal),
                member.PropertyType);
            if (property.IsNullable)
            {
                value = Expression.Condition(
                    Expression.Call(reader, nameof(DbDataReader.IsDBNull), null, ordinal),
                    Expression.Default(member.PropertyType),
                    value);
            }

            columns.Add(property.GetColumnName());
            bindings.Add(Expression.Bind(member, value));
        }

        var body = Expression.MemberInit(Expression.New(typeof(T)), bindings);
        return ([.. columns], Expression.Lambda<Func<DbDataReader, int[], T>>(body, reader, ordinals).Compile());
    }

    private interface IPart
    {
        DbCommand CreateCommand();
        Task LoadAsync(CancellationToken cancellationToken);
        Task ReadAsync(DbDataReader reader, CancellationToken cancellationToken);
    }

    /// <summary>The rows of one query, available after <see cref="ExecuteAsync"/>.</summary>
    public sealed class Result<T> : IPart
    {
        private readonly IQueryable<T> _query;
        private readonly Func<DbDataReader, Func<T>> _open;
        private List<T>? _rows;

        internal Result(IQueryable<T> query, Func<DbDataReader, Func<T>> open)
        {
            _query = query;
            _open = open;
        }

        public List<T> Rows => _rows ?? throw new InvalidOperationException("The batch has not run yet.");

        DbCommand IPart.CreateCommand() => _query.CreateDbCommand();

        async Task IPart.LoadAsync(CancellationToken cancellationToken) =>
            _rows = await _query.ToListAsync(cancellationToken).ConfigureAwait(false);

        async Task IPart.ReadAsync(DbDataReader reader, CancellationToken cancellationToken)
        {
            var read = _open(reader);
            var rows = new List<T>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rows.Add(read());
            }

            _rows = rows;
        }
    }
}
