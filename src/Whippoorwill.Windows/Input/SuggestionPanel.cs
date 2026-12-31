using System.Collections.Generic;
using System.Linq;

using Whippoorwill.Win32;

using static Windows.Win32.UI.Accessibility.NavigateDirection;

namespace Whippoorwill.Windows.Input;

/// <summary>Recognizes highlighted items in the original suggestion panel.</summary>
internal sealed class SuggestionPanel
{
    private const int MaxChildren = 32;

    private readonly UiaElement _panel;
    private readonly string _role;
    private readonly List<UiaElement> _actions = [];

    internal SuggestionPanel(UiaTree tree, UiaElement highlighted, SuggestionPanel? previous)
    {
        _panel = Find(tree.FindPathToWindow(highlighted)) ?? highlighted;
        _role = highlighted.Role;
        if (!TargetClassifier.IsActionRole(_role))
        {
            return;
        }

        // Reopening a palette with its old filter can hide previously available commands.
        if (previous is not null && _role == previous._role && tree.AreSame(_panel, previous._panel))
        {
            _actions = previous._actions;
            return;
        }

        // Chromium can keep the old caret when a new button takes real focus in the same panel.
        _actions.Add(highlighted);
        var item = tree.Move(_panel, NavigateDirection_FirstChild);
        for (var i = 0; item is not null && i < MaxChildren; i++)
        {
            if (item.Role == _role && !tree.AreSame(item, highlighted))
            {
                _actions.Add(item);
            }

            item = tree.Move(item, NavigateDirection_NextSibling);
        }
    }

    internal static UiaElement? Find(IEnumerable<UiaElement> path)
    {
        return path.FirstOrDefault(part => part.Role is "List" or "Tree" or "Menu");
    }

    internal bool Recognizes(UiaTree tree, UiaElement[] path)
    {
        var item = path[0];
        return item.Role == _role && tree.AreSame(_panel, Find(path) ?? item) &&
            (_actions.Count == 0 || _actions.Exists(SameAction));

        bool SameAction(UiaElement action)
        {
            return action.Name == item.Name && (action.AutomationId.Length > 0
                ? action.AutomationId == item.AutomationId
                : tree.AreSame(action, item));
        }
    }
}
