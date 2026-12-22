using Xunit;

// WPF package-part loading uses shared state and is not safe across parallel test threads.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
