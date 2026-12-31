using RFIDAPI.Helpers;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace RFIDAPI.Tests;

public class UhfApiConcurrencyTests
{

    [Fact]
    public async Task RunExclusive_serializesConcurrentOperations()
    {
        var activeOperations = 0;
        var maximumActiveOperations = 0;

        Task<bool> RunOperation() => UhfApiGate.RunExclusiveAsync(async () =>
        {
            var active = Interlocked.Increment(ref activeOperations);
            UpdateMaximum(ref maximumActiveOperations, active);
            await Task.Delay(50);
            Interlocked.Decrement(ref activeOperations);
            return true;
        });

        await Task.WhenAll(Task.Run(RunOperation), Task.Run(RunOperation));

        Assert.Equal(1, maximumActiveOperations);
    }

    [Fact]
    public async Task RunOnReaderAsync_serializesAndSelectsEachRequestedReader()
    {
        var activeOperations = 0;
        var maximumActiveOperations = 0;
        var selectedReaders = new List<int>();

        async Task<int> RunForReader(int readerId) => await UhfApiGate.RunOnReaderAsync(
            readerId,
            selectedId =>
            {
                selectedReaders.Add(selectedId);
                return true;
            },
            async () =>
            {
                var active = Interlocked.Increment(ref activeOperations);
                UpdateMaximum(ref maximumActiveOperations, active);
                await Task.Delay(50);
                Interlocked.Decrement(ref activeOperations);
                return selectedReaders[^1];
            },
            -1);

        var results = await Task.WhenAll(Task.Run(() => RunForReader(11)), Task.Run(() => RunForReader(22)));

        Assert.Equal(1, maximumActiveOperations);
        Assert.Equal(new[] { 11, 22 }, results.Order().ToArray());
        Assert.Equal(new[] { 11, 22 }, selectedReaders.Order().ToArray());
    }

    private static void UpdateMaximum(ref int maximum, int value)
    {
        int observed;
        do
        {
            observed = Volatile.Read(ref maximum);
            if (observed >= value)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref maximum, value, observed) != observed);
    }
}
