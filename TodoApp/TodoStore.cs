namespace TodoApp;

/// <summary>A single item in the list.</summary>
public record Todo(long Id, string Title, bool Done);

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
            var todo = new Todo(_nextId++, title, Done: false);
            _todos.Add(todo);
            return todo;
        }
    }

    /// <summary>Marks a todo as done or not done. Returns null if the id is unknown.</summary>
    public Todo? SetDone(long id, bool done)
    {
        lock (_lock)
        {
            var i = _todos.FindIndex(t => t.Id == id);
            if (i < 0) return null;
            return _todos[i] = _todos[i] with { Done = done };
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
}
