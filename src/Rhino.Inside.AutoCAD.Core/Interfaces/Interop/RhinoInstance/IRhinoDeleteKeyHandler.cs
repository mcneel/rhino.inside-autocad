namespace Rhino.Inside.AutoCAD.Core.Interfaces;

/// <summary>
/// Makes the Delete and Backspace keys delete the selected Rhino objects, as they do in
/// standalone Rhino.
/// </summary>
/// <remarks>
/// Inside AutoCAD the keys reach Rhino but do nothing: Rhino handles them in its own
/// message loop, which does not run while AutoCAD's loop dispatches Rhino's windows.
/// </remarks>
public interface IRhinoDeleteKeyHandler : IDisposable
{
    /// <summary>
    /// Starts watching for the Delete and Backspace keys aimed at Rhino's windows.
    /// </summary>
    /// <param name="rhinoMainWindow">
    /// Rhino's main window. Keys count as Rhino's when their target window is this window
    /// or sits in a window it owns, such as a floating viewport or command line.
    /// </param>
    /// <remarks>
    /// Does nothing if already attached or if <paramref name="rhinoMainWindow"/> is zero.
    /// </remarks>
    void Attach(IntPtr rhinoMainWindow);
}
