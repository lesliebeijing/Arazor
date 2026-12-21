using Xunit;

// One window at a time: the tests open the application, and an environment variable says which repository it shows.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace GitClient.Tests;
