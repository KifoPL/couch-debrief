using CouchDebrief.App.ViewModels;

namespace CouchDebrief.Tests;

/// <summary>The end of the conversation, which is where the coach says what is new.</summary>
static class Says
{
    public static TalkItem Newest(this MainViewModel vm) => vm.Talk[^1];

    /// <summary>Presses the link under the newest bubble, which must be there.</summary>
    public static void Press(this MainViewModel vm)
    {
        var item = vm.Newest();
        Assert.True(item.HasAction, item.Note);
        vm.RunTalkActionCommand.Execute(item);
    }
}
