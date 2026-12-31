using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace CouchDebrief.App.Views;

/// <summary>A text block for <see cref="JohnText"/>. A plain one tells a screen reader the text as it is drawn, taken apart into letters and marks, and
/// speaks up at every change of it; this one goes by its automation name.</summary>
public sealed class JohnWords : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer : ControlAutomationPeer
    {
        public Peer(JohnWords owner) : base(owner) => owner.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutomationProperties.NameProperty) RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, e.OldValue, e.NewValue);
        };

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
    }
}
