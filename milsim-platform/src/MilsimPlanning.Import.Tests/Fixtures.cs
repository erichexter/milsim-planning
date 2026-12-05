using System.Text;

namespace MilsimPlanning.Import.Tests;

/// <summary>Loads the synthetic fixtures. No fixture holds a real person's details.</summary>
internal static class Fixtures
{
    internal static string Path(string name) =>
        System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    internal static string Text(string name) => File.ReadAllText(Path(name));

    internal static Stream Open(string name) => File.OpenRead(Path(name));

    /// <summary>Wraps text as a stream, so a test can feed the engine something built in the test itself.</summary>
    internal static Stream StreamOf(string text, bool withBom = false)
    {
        var bytes = withBom
            ? Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray()
            : Encoding.UTF8.GetBytes(text);
        return new MemoryStream(bytes);
    }
}
