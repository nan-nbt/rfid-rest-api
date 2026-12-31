namespace RFIDAPI.Helpers;

internal static class UhfApiGate
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    internal static async Task<T> RunExclusiveAsync<T>(Func<Task<T>> operation)
    {
        await Gate.WaitAsync();
        try
        {
            return await operation();
        }
        finally
        {
            Gate.Release();
        }
    }

    internal static T RunExclusive<T>(Func<T> operation)
    {
        Gate.Wait();
        try
        {
            return operation();
        }
        finally
        {
            Gate.Release();
        }
    }

    internal static Task<T> RunOnReaderAsync<T>(
        int linkId,
        Func<int, bool> selectLink,
        Func<Task<T>> operation,
        T selectionFailed)
    {
        return RunExclusiveAsync(async () =>
        {
            if (!selectLink(linkId))
            {
                return selectionFailed;
            }

            return await operation();
        });
    }

    internal static T RunOnReader<T>(int linkId, Func<int, bool> selectLink, Func<T> operation, T selectionFailed)
    {
        return RunExclusive(() => selectLink(linkId) ? operation() : selectionFailed);
    }
}
