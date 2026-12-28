namespace TodoApp;

/// <summary>A file in QFiles that is attached to a todo. The app keeps its id and name, never its content.</summary>
public record TodoFile(string Id, string Name);

/// <summary>A single item in the list.</summary>
public record Todo(long Id, string Title, bool Done, IReadOnlyList<TodoFile> Files);

/// <summary>
/// Keeps todos in memory. The lock is needed because the server handles
/// requests at the same time on several threads.
/// </summary>
public class TodoStore
{
    private readonly Lock _lock = new();
    private readonly List<Todo> _todos = [];
    private long _nextId = 1;

    /// <summary>Returns a copy of all todos, oldest first.</summary>
    public List<Todo> List()
    {
        lock (_lock)
        {
            return [.. _todos];
        }
    }

    /// <summary>Creates a new todo and returns it.</summary>
    public Todo Add(string title)
    {
        lock (_lock)
        {
            var todo = new Todo(_nextId++, title, Done: false, Files: []);
            _todos.Add(todo);
            return todo;
        }
    }

    /// <summary>Marks a todo as done or not done. Returns null if the id is unknown.</summary>
    public Todo? SetDone(long id, bool done) => Change(id, todo => todo with { Done = done });

    /// <summary>Attaches a file, once. Returns null if the todo is unknown.</summary>
    public Todo? AddFile(long id, TodoFile file) =>
        Change(id, todo => todo with { Files = [.. todo.Files.Where(f => f.Id != file.Id), file] });

    /// <summary>Takes a file off a todo. Returns null if the todo is unknown.</summary>
    public Todo? RemoveFile(long id, string fileId) =>
        Change(id, todo => todo with { Files = [.. todo.Files.Where(f => f.Id != fileId)] });

    /// <summary>Whether the file is attached to the todo.</summary>
    public bool HasFile(long id, string fileId)
    {
        lock (_lock)
        {
            return _todos.Any(t => t.Id == id && t.Files.Any(f => f.Id == fileId));
        }
    }

    /// <summary>Removes a todo. Returns false if the id is unknown.</summary>
    public bool Delete(long id)
    {
        lock (_lock)
        {
            return _todos.RemoveAll(t => t.Id == id) > 0;
        }
    }

    private Todo? Change(long id, Func<Todo, Todo> change)
    {
        lock (_lock)
        {
            var i = _todos.FindIndex(t => t.Id == id);
            return i < 0 ? null : _todos[i] = change(_todos[i]);
        }
    }
}
