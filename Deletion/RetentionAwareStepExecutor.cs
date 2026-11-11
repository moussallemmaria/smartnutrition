namespace SmartNutrition.Deletion;

// Runs the retention steps for one disposable account. It is not registered in the shared host.
public sealed class RetentionAwareStepExecutor : IDeletionStepExecutor
{
    private readonly DisposableAccount _account;
    private readonly RetentionPolicy _policy;
    private readonly IUserStorageCleanup _storage;
    private readonly IUserAuthCleanup _auth;

    public RetentionAwareStepExecutor(
        DisposableAccount account,
        RetentionPolicy policy,
        IUserStorageCleanup storage,
        IUserAuthCleanup auth)
    {
        _account = account;
        _policy = policy;
        _storage = storage;
        _auth = auth;
    }

    public Task ExecuteAsync(string step, DeletionWorkItem item, CancellationToken cancellationToken)
    {
        if (item.DeletionRequestId != _account.RequestId)
        {
            throw new DeletionStepException("request_mismatch");
        }

        return AccountCleanup.ExecuteAsync(step, _account, _policy, _storage, _auth, cancellationToken);
    }
}
