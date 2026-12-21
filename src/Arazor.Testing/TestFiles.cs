using System;
using System.IO;

namespace Arazor.Testing;

/// <summary>Where a test puts what it writes, and where it finds what the repository keeps.</summary>
public static class TestFiles
{
    /// <summary>
    /// A new, empty directory under the temp folder of this machine, under a folder named after the test project
    /// (<c>TestFiles.NewDirectory("BranchTests")</c>): one per call, so that tests never see each other's files.
    /// </summary>
    public static string NewDirectory(string name)
    {
        var directory = Path.Combine(Path.GetTempPath(), name, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <summary>
    /// The first folder upwards from the one the test assembly runs in that holds <paramref name="fileName"/>: the
    /// folder of the solution, for a test that reads a file the repository keeps (an asset of a demo, a sample project).
    /// </summary>
    public static string FindUpwards(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, fileName))) directory = directory.Parent;
        return directory?.FullName ?? throw new FileNotFoundException($"No folder upwards of {AppContext.BaseDirectory} has {fileName}", fileName);
    }
}
