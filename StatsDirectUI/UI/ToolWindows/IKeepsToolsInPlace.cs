namespace StatsDirect.UI.ToolWindows;

/// <summary>
/// A dialog about StatsDirect itself, such as AI Options, a set-up window or About. It needs no tool beside it, so Help,
/// Calculator and AI Assist stay where they are while it is open. Beside every other dialog they move out, to be used with it.
/// </summary>
internal interface IKeepsToolsInPlace;
