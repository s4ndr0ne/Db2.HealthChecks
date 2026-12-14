using System.Data;
using System.Data.Common;

#pragma warning disable CS8764, CS8765 // Test doubles intentionally implement BCL provider contracts across TFMs.

namespace Db2.HealthChecks.Tests;

internal class SuccessfulDbConnection : DbConnection
{
    private readonly TaskCompletionSource _disposedSource =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ConnectionState _state = ConnectionState.Closed;

    public override string? ConnectionString { get; set; }
    public override string Database => "test";
    public override string DataSource => "test";
    public override string ServerVersion => "1.0";
    public override ConnectionState State => _state;

    public Task DisposedTask => _disposedSource.Task;

    public Func<CancellationToken, Task>? OpenAsyncOverride { get; set; }
    public Func<CancellationToken, Task<object?>>? ExecuteScalarAsyncOverride { get; set; }
    public Exception? DisposeException { get; set; }
    public int OpenCount { get; private set; }
    public int ExecuteScalarCount { get; private set; }
    public string? LastCommandText { get; private set; }
    public int LastCommandTimeout { get; private set; }
    public bool WasDisposed { get; private set; }

    public override Task OpenAsync(CancellationToken cancellationToken)
    {
        OpenCount++;
        if (OpenAsyncOverride is not null)
        {
            return OpenAsyncOverride(cancellationToken);
        }

        _state = ConnectionState.Open;
        return Task.CompletedTask;
    }

    public override void Open() => _state = ConnectionState.Open;

    public override void Close() => _state = ConnectionState.Closed;

    public override void ChangeDatabase(string databaseName)
    {
    }

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
        throw new NotSupportedException();

    protected override DbCommand CreateDbCommand() => new SuccessfulDbCommand(this);

    internal void RecordCommand(DbCommand command)
    {
        LastCommandText = command.CommandText;
        LastCommandTimeout = command.CommandTimeout;
    }

    internal Task<object?> ExecuteScalarAsyncCore(CancellationToken cancellationToken)
    {
        ExecuteScalarCount++;
        return ExecuteScalarAsyncOverride?.Invoke(cancellationToken) ?? Task.FromResult<object?>(1);
    }

    protected override void Dispose(bool disposing)
    {
        WasDisposed = true;
        _disposedSource.TrySetResult();
        base.Dispose(disposing);

        if (disposing && DisposeException is not null)
        {
            throw DisposeException;
        }
    }
}

internal sealed class FailingDbConnection : SuccessfulDbConnection
{
    public override Task OpenAsync(CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Cannot connect.");

    public override void Open() => throw new InvalidOperationException("Cannot connect.");
}

internal sealed class ProviderCancellingDbConnection : SuccessfulDbConnection
{
    public override Task OpenAsync(CancellationToken cancellationToken) =>
        throw new OperationCanceledException("The provider cancelled the operation.");
}

internal sealed class BlockingDbConnection : SuccessfulDbConnection
{
    public override async Task OpenAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, cancellationToken);
    }
}

internal sealed class CancellationIgnoringDbConnection : SuccessfulDbConnection
{
    public override async Task OpenAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(5));
    }
}

internal class FakeDbProviderFactory : DbProviderFactory
{
    private readonly Func<DbConnection>? _connectionFactory;

    public FakeDbProviderFactory()
    {
    }

    public FakeDbProviderFactory(Func<DbConnection> connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public override DbConnection CreateConnection() =>
        _connectionFactory?.Invoke() ?? new SuccessfulDbConnection();
}

internal sealed class SuccessfulDbCommand : DbCommand
{
    private readonly SuccessfulDbConnection _connection;

    public SuccessfulDbCommand(SuccessfulDbConnection connection) => _connection = connection;

    public override string? CommandText { get; set; }
    public override int CommandTimeout { get; set; }
    public override CommandType CommandType { get; set; }
    public override bool DesignTimeVisible { get; set; }
    public override UpdateRowSource UpdatedRowSource { get; set; }
    protected override DbConnection? DbConnection { get; set; }
    protected override DbParameterCollection DbParameterCollection { get; } = new EmptyDbParameterCollection();
    protected override DbTransaction? DbTransaction { get; set; }

    public override void Cancel()
    {
    }

    public override int ExecuteNonQuery() => 1;

    public override object ExecuteScalar()
    {
        _connection.RecordCommand(this);
        return 1;
    }

    public override Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
    {
        _connection.RecordCommand(this);
        return _connection.ExecuteScalarAsyncCore(cancellationToken);
    }

    public override void Prepare()
    {
    }

    protected override DbParameter CreateDbParameter() => throw new NotSupportedException();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
        throw new NotSupportedException();
}

internal sealed class EmptyDbParameterCollection : DbParameterCollection
{
    public override int Count => 0;
    public override object SyncRoot { get; } = new();

    public override int Add(object value) => throw new NotSupportedException();
    public override void AddRange(Array values) => throw new NotSupportedException();
    public override void Clear()
    {
    }

    public override bool Contains(object value) => false;
    public override bool Contains(string value) => false;
    public override void CopyTo(Array array, int index)
    {
    }

    public override IEnumerator<object> GetEnumerator() => Enumerable.Empty<object>().GetEnumerator();
    public override int IndexOf(object value) => -1;
    public override int IndexOf(string value) => -1;
    public override void Insert(int index, object value) => throw new NotSupportedException();
    public override void Remove(object value) => throw new NotSupportedException();
    public override void RemoveAt(int index) => throw new NotSupportedException();
    public override void RemoveAt(string parameterName) => throw new NotSupportedException();

    protected override DbParameter GetParameter(int index) => throw new IndexOutOfRangeException();
    protected override DbParameter GetParameter(string parameterName) => throw new IndexOutOfRangeException();
    protected override void SetParameter(int index, DbParameter value) => throw new NotSupportedException();
    protected override void SetParameter(string parameterName, DbParameter value) => throw new NotSupportedException();
}
