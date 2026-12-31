namespace CouchDebrief.Core;

/// <summary>Tells a log that saves fail: one line when it starts, and none until a save worked again. Only what was saved and the exception's
/// type go in, for its message can hold a path.</summary>
public sealed class SaveFailures
{
    bool _failing;

    /// <param name="error">Null when the save worked.</param>
    public void Note(Action<string>? log, string what, Exception? error)
    {
        var first = error is not null && !_failing;
        _failing = error is not null;
        if (first) log?.Invoke($"{what} not saved, {error!.GetType().Name}");
    }
}
