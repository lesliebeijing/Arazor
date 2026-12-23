using Xunit;

// One test at a time: they open windows, and read what the others would change.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ArazorApp.Tests;
