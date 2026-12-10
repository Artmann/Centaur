namespace Centaur.Core.Hosting;

public interface ISuggestionProvider : IProvider
{
    /// <summary>
    /// Past commands that start with <paramref name="input"/>, best first: those run in
    /// <paramref name="directory"/>, then in its ancestors, then anywhere. An empty input
    /// returns only the folder's and its ancestors' commands.
    /// </summary>
    IReadOnlyList<string> GetSuggestions(string input, string? directory, int limit);
    void RecordCommand(string command, string? directory);
}
