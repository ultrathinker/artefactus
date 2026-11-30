using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Artefactus.Desktop;

/// <summary>
/// The two things of the WebView2 controller that neither Avalonia.Controls.WebView nor the managed WebView2 wrapper
/// exposes for a controller created by someone else: the accelerator keys pressed inside the page, and the switch that stops
/// files dropped on the page from opening there. Both go straight through the documented COM ABI of WebView2.h
/// (ICoreWebView2Controller slots 19/20, ICoreWebView2Controller4 slot 37) with one hand-made event handler object.
/// </summary>
internal sealed unsafe class ControllerHooks : IDisposable
{
    static readonly Guid HandlerIid = new("b29c7e28-fa79-41a8-8e44-65811c76dcb2");
    static readonly Guid UnknownIid = new("00000000-0000-0000-c000-000000000046");
    static readonly Guid Controller4Iid = new("97d418d5-a426-4e49-a151-e1a10f327d9e");
    static readonly nint* SharedVtbl = CreateVtbl();

    const int MoveFocusSlot = 12;
    const int AddAcceleratorKeyPressedSlot = 19;
    const int RemoveAcceleratorKeyPressedSlot = 20;
    const int PutAllowExternalDropSlot = 37;

    /// <summary>Called with (key event kind, virtual key); returning true marks the key handled, so the page never sees it.</summary>
    public delegate bool AcceleratorCallback(int kind, uint virtualKey);

    struct HandlerObject
    {
        public nint* Vtbl;
        public int RefCount;
        public nint Target;
    }

    readonly nint _controller;
    readonly AcceleratorCallback _callback;
    readonly GCHandle _self;
    HandlerObject* _handler;
    long _token;
    bool _disposed;

    ControllerHooks(nint controller, AcceleratorCallback callback)
    {
        _controller = controller;
        _callback = callback;
        Marshal.AddRef(controller);
        _self = GCHandle.Alloc(this);
    }

    /// <summary>Hooks the accelerator keys and turns off external drops; returns null when the controller refuses.</summary>
    public static ControllerHooks? TryAttach(nint controller, AcceleratorCallback callback)
    {
        if (controller == 0) return null;
        var hooks = new ControllerHooks(controller, callback);
        try
        {
            hooks.Subscribe();
            hooks.DisableExternalDrop();
            return hooks;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            AppLog.Warn("The web view keys could not be hooked: " + e.Message);
            hooks.Dispose();
            return null;
        }
    }

    void Subscribe()
    {
        _handler = (HandlerObject*)NativeMemory.Alloc((nuint)sizeof(HandlerObject));
        _handler->Vtbl = SharedVtbl;
        _handler->RefCount = 1;
        _handler->Target = GCHandle.ToIntPtr(_self);
        long token;
        var add = (delegate* unmanaged[Stdcall]<nint, nint, long*, int>)(*(nint**)_controller)[AddAcceleratorKeyPressedSlot];
        Marshal.ThrowExceptionForHR(add(_controller, (nint)_handler, &token));
        _token = token;
    }

    /// <summary>
    /// Hands the keyboard to the page (ICoreWebView2Controller.MoveFocus, reason "programmatic") and answers with the
    /// result code of the browser: 0 when it took the keyboard, 0x80070057 while the window is minimized. Never throws.
    /// </summary>
    public int MoveFocus()
    {
        if (_disposed) return unchecked((int)0x80004005); // E_FAIL
        var move = (delegate* unmanaged[Stdcall]<nint, int, int>)(*(nint**)_controller)[MoveFocusSlot];
        return move(_controller, 0);
    }

    void DisableExternalDrop()
    {
        var iid = Controller4Iid;
        if (Marshal.QueryInterface(_controller, in iid, out var controller4) != 0 || controller4 == 0) return;
        try
        {
            var put = (delegate* unmanaged[Stdcall]<nint, int, int>)(*(nint**)controller4)[PutAllowExternalDropSlot];
            put(controller4, 0);
        }
        finally
        {
            Marshal.Release(controller4);
        }
    }

    static nint* CreateVtbl()
    {
        var vtbl = (nint*)NativeMemory.Alloc((nuint)(4 * sizeof(nint)));
        vtbl[0] = (nint)(delegate* unmanaged[Stdcall]<HandlerObject*, Guid*, nint*, int>)&QueryInterface;
        vtbl[1] = (nint)(delegate* unmanaged[Stdcall]<HandlerObject*, uint>)&AddRef;
        vtbl[2] = (nint)(delegate* unmanaged[Stdcall]<HandlerObject*, uint>)&Release;
        vtbl[3] = (nint)(delegate* unmanaged[Stdcall]<HandlerObject*, nint, nint, int>)&Invoke;
        return vtbl;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int QueryInterface(HandlerObject* self, Guid* iid, nint* result)
    {
        if (*iid == HandlerIid || *iid == UnknownIid)
        {
            Interlocked.Increment(ref self->RefCount);
            *result = (nint)self;
            return 0;
        }

        *result = 0;
        return unchecked((int)0x80004002); // E_NOINTERFACE
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static uint AddRef(HandlerObject* self) => (uint)Interlocked.Increment(ref self->RefCount);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static uint Release(HandlerObject* self)
    {
        var count = Interlocked.Decrement(ref self->RefCount);
        if (count == 0) NativeMemory.Free(self);
        return (uint)count;
    }

    // ICoreWebView2AcceleratorKeyPressedEventArgs: get_KeyEventKind = 3, get_VirtualKey = 4, put_Handled = 8.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int Invoke(HandlerObject* self, nint sender, nint args)
    {
        try
        {
            if (self->Target == 0 || GCHandle.FromIntPtr(self->Target).Target is not ControllerHooks hooks) return 0;
            var vtbl = *(nint**)args;
            int kind;
            uint key;
            if (((delegate* unmanaged[Stdcall]<nint, int*, int>)vtbl[3])(args, &kind) != 0) return 0;
            if (((delegate* unmanaged[Stdcall]<nint, uint*, int>)vtbl[4])(args, &key) != 0) return 0;
            if (hooks._callback(kind, key)) ((delegate* unmanaged[Stdcall]<nint, int, int>)vtbl[8])(args, 1);
        }
        catch (Exception e)
        {
            // Nothing may cross the COM boundary.
            AppLog.Warn("A web view key could not be handled: " + e.Message);
        }

        return 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_handler is not null)
        {
            try
            {
                var remove = (delegate* unmanaged[Stdcall]<nint, long, int>)(*(nint**)_controller)[RemoveAcceleratorKeyPressedSlot];
                remove(_controller, _token);
            }
            catch (Exception e) when (e is COMException or InvalidOperationException)
            {
                // The controller is already closed.
            }

            _handler->Target = 0;
            ((delegate* unmanaged[Stdcall]<HandlerObject*, uint>)SharedVtbl[2])(_handler);
            _handler = null;
        }

        _self.Free();
        Marshal.Release(_controller);
    }
}
