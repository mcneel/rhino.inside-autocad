using Autodesk.AutoCAD.ApplicationServices;
using Rhino.Commands;
using Rhino.Display;
using Rhino.Inside.AutoCAD.Core;
using Rhino.Inside.AutoCAD.Core.Interfaces;
using Rhino.Inside.AutoCAD.Core.State;
using Rhino.Inside.AutoCAD.Services;
using System.Runtime.InteropServices;
using System.Text;
using CoreApplication = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace Rhino.Inside.AutoCAD.Interop;

/// <inheritdoc cref="IRhinoDeleteKeyHandler"/>
/// <remarks>
/// Only a key pressed on its own, in a viewport or the empty command line, while no Rhino
/// command runs and something is selected. Text boxes in Rhino's panels are unaffected.
/// </remarks>
public class RhinoDeleteKeyHandler : IRhinoDeleteKeyHandler
{
    [DllImport("user32.dll")]
    private static extern short GetKeyState(int virtualKey);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsChild(IntPtr parentWindow, IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(
        IntPtr window, StringBuilder className, int maxCount);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowTextLength(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    private const string _rhinoDeleteScript = ApplicationConstants.RhinoDeleteScript;
    private const string _rhinoCommandLineWindowClass =
        ApplicationConstants.RhinoCommandLineWindowClass;

    private const string _mfcWindowClassPrefix =
        ApplicationConstants.MfcWindowClassPrefix;

    private const int WM_KEYDOWN = 0x0100;

    private const int VK_BACK = 0x08;
    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;
    private const int VK_DELETE = 0x2E;

    private const uint GA_ROOT = 2;
    private const uint GW_OWNER = 4;

    private const int GWL_STYLE = -16;
    private const long ES_READONLY = 0x0800;

    /// <summary>
    /// How many owners up from a top-level window are searched for Rhino's main window.
    /// </summary>
    private const int _maxOwnerDepth = 16;

    private const int _classNameCapacity = 256;

    /// <summary>
    /// Contains failures in handlers reached from AutoCAD's native message loop.
    /// </summary>
    private readonly IAutocadGuard _autocadGuard = new AutocadGuard();

    private IntPtr _rhinoMainWindow = IntPtr.Zero;

    private bool _attached;

    /// <summary>
    /// True while a Delete command is waiting for AutoCAD to be idle.
    /// </summary>
    private bool _deletePending;

    private bool _disposed;

    /// <inheritdoc />
    public void Attach(IntPtr rhinoMainWindow)
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(RhinoDeleteKeyHandler));

        if (_attached || rhinoMainWindow == IntPtr.Zero)
            return;

        _rhinoMainWindow = rhinoMainWindow;

        CoreApplication.PreTranslateMessage += this.OnPreTranslateMessage;

        _attached = true;
    }

    /// <summary>
    /// Takes over a Delete or Backspace key-down meant to delete the selected objects.
    /// </summary>
    /// <remarks>
    /// Raised for every message AutoCAD's loop handles, mouse moves included, so anything
    /// but a key-down returns before any other work.
    /// </remarks>
    private void OnPreTranslateMessage(object sender, PreTranslateMessageEventArgs e)
    {
        var message = e.Message;

        if (message.message != WM_KEYDOWN) return;

        var virtualKey = message.wParam.ToInt64();

        if (virtualKey != VK_DELETE && virtualKey != VK_BACK) return;

        _autocadGuard.Run(() =>
        {
            if (this.ShouldDelete(message.hwnd) == false) return;

            e.Handled = true;

            this.ScheduleDelete();
        }, nameof(this.OnPreTranslateMessage));
    }

    /// <summary>
    /// Whether a Delete or Backspace key-down aimed at <paramref name="targetWindow"/>
    /// should delete the selected Rhino objects.
    /// </summary>
    private bool ShouldDelete(IntPtr targetWindow)
    {
        if (ApplicationState.IsShuttingDown || IsModifierDown()) return false;

        if (this.IsRhinoWindow(targetWindow) == false) return false;

        if (RhinoDoc.ActiveDoc is not RhinoDoc rhinoDoc) return false;

        if (Command.InCommand()) return false;

        var selectedObjects = rhinoDoc.Objects.GetSelectedObjects(false, false);

        if (selectedObjects.Any() == false) return false;

        return IsViewport(rhinoDoc, targetWindow) || IsEmptyCommandLine(targetWindow);
    }

    /// <summary>
    /// Runs Rhino's Delete command once AutoCAD is idle. A request made while one is
    /// pending, such as from a held key repeating, is merged into it.
    /// </summary>
    private void ScheduleDelete()
    {
        if (_deletePending) return;

        _deletePending = true;

        CoreApplication.Idle += this.OnIdle;
    }

    /// <summary>
    /// Runs the scheduled Delete command.
    /// </summary>
    /// <remarks>
    /// Unsubscribes before doing any work, so a failure cannot repeat on every idle tick.
    /// </remarks>
    private void OnIdle(object? sender, EventArgs e)
    {
        CoreApplication.Idle -= this.OnIdle;

        _deletePending = false;

        _autocadGuard.Run(() =>
        {
            if (ApplicationState.IsShuttingDown) return;

            if (RhinoDoc.ActiveDoc is not RhinoDoc rhinoDoc) return;

            RhinoApp.RunScript(rhinoDoc.RuntimeSerialNumber, _rhinoDeleteScript, true);
        }, nameof(this.OnIdle));
    }

    /// <summary>
    /// True when the window is Rhino's main window or sits in a window it owns.
    /// </summary>
    private bool IsRhinoWindow(IntPtr window)
    {
        if (window == IntPtr.Zero) return false;

        var topLevelWindow = GetAncestor(window, GA_ROOT);

        for (var depth = 0;
             topLevelWindow != IntPtr.Zero && depth < _maxOwnerDepth;
             depth++)
        {
            if (topLevelWindow == _rhinoMainWindow) return true;

            topLevelWindow = GetWindow(topLevelWindow, GW_OWNER);
        }

        return false;
    }

    /// <summary>
    /// True when the window is one of the document's viewports, or inside one.
    /// </summary>
    private static bool IsViewport(RhinoDoc rhinoDoc, IntPtr window)
    {
        foreach (var view in rhinoDoc.Views.GetViewList(ViewTypeFilter.All))
        {
            var viewWindow = view.Handle;

            if (viewWindow == window || IsChild(viewWindow, window)) return true;
        }

        return false;
    }

    /// <summary>
    /// True when the window is the text box of Rhino's command line and nothing is typed
    /// in it.
    /// </summary>
    /// <remarks>
    /// Rhino exposes no handle to its command line, so it is recognised by shape: an
    /// editable rich-edit box whose parent is an MFC window. Text boxes in Rhino's panels
    /// are WPF or Win32 edit controls and do not match. The caller has already checked
    /// that the window belongs to Rhino.
    /// </remarks>
    private static bool IsEmptyCommandLine(IntPtr window)
    {
        if (GetWindowClassName(window) != _rhinoCommandLineWindowClass) return false;

        var style = GetWindowLongPtr(window, GWL_STYLE).ToInt64();

        if ((style & ES_READONLY) != 0) return false;

        var parentClassName = GetWindowClassName(GetParent(window));

        var hasMfcParent =
            parentClassName.StartsWith(_mfcWindowClassPrefix, StringComparison.Ordinal);

        if (hasMfcParent == false) return false;

        return GetWindowTextLength(window) == 0;
    }

    private static string GetWindowClassName(IntPtr window)
    {
        if (window == IntPtr.Zero) return string.Empty;

        var className = new StringBuilder(_classNameCapacity);

        _ = GetClassName(window, className, className.Capacity);

        return className.ToString();
    }

    /// <summary>
    /// True when Shift, Ctrl or Alt is held, read from the key state as of the message
    /// being handled: Delete and Backspace only delete when pressed on their own.
    /// </summary>
    private static bool IsModifierDown() =>
        IsKeyDown(VK_SHIFT) || IsKeyDown(VK_CONTROL) || IsKeyDown(VK_MENU);

    private static bool IsKeyDown(int virtualKey) => GetKeyState(virtualKey) < 0;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;

        if (_attached)
            CoreApplication.PreTranslateMessage -= this.OnPreTranslateMessage;

        if (_deletePending)
            CoreApplication.Idle -= this.OnIdle;

        _attached = false;
        _deletePending = false;
        _disposed = true;
    }
}
