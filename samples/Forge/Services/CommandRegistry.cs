namespace Forge.Services;

public sealed class ForgeCommand
{
    public ForgeCommand(string id, string title, string shortcut, Func<Task> execute, Func<bool>? canExecute)
    {
        Id = id;
        Title = title;
        Shortcut = shortcut;
        Execute = execute;
        CanExecute = canExecute;
    }

    public string Id { get; }

    public string Title { get; }

    public string Shortcut { get; }

    public Func<Task> Execute { get; }

    public Func<bool>? CanExecute { get; }
}

/// <summary>Commands shown by the command palette. Every action the window offers should be reachable from here.</summary>
public sealed class CommandRegistry
{
    private readonly List<ForgeCommand> _commands = new();

    public IReadOnlyList<ForgeCommand> All => _commands;

    public ForgeCommand? Find(string id) => _commands.FirstOrDefault(command => command.Id == id);

    public void Register(string id, string title, string shortcut, Func<Task> execute, Func<bool>? canExecute = null)
    {
        if (_commands.Any(command => command.Id == id))
            throw new InvalidOperationException($"Command {id} is already registered.");
        _commands.Add(new ForgeCommand(id, title, shortcut, execute, canExecute));
    }

    public void Register(string id, string title, string shortcut, Action execute, Func<bool>? canExecute = null)
        => Register(id, title, shortcut, () =>
        {
            execute();
            return Task.CompletedTask;
        }, canExecute);

    public async Task<bool> ExecuteAsync(string id)
    {
        var command = Find(id);
        if (command == null) return false;
        if (command.CanExecute?.Invoke() == false) return false;
        await command.Execute();
        return true;
    }
}
