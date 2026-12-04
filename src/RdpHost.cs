// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Falconea.ViridianManager
{
    // Subset of the RDP control's event dispinterface (mstscax.dll). Unlisted DISPIDs are ignored.
    [ComImport, Guid("336D5562-EFA8-482E-8CB3-C5C0FC7A7DB6"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    public interface IMsTscAxEvents
    {
        [DispId(1)] void OnConnecting();
        [DispId(2)] void OnConnected();
        [DispId(3)] void OnLoginComplete();
        [DispId(4)] void OnDisconnected(int discReason);
        [DispId(5)] void OnEnterFullScreenMode();
        [DispId(6)] void OnLeaveFullScreenMode();
        [DispId(10)] void OnFatalError(int errorCode);
        [DispId(12)] void OnRemoteDesktopSizeChange(int width, int height);
    }

    [ComImport, Guid("302D8188-0052-4807-806A-362B628F9AC5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMsRdpExtendedSettings
    {
        void set_Property([In, MarshalAs(UnmanagedType.BStr)] string name, [In] ref object value);
        object get_Property([In, MarshalAs(UnmanagedType.BStr)] string name);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class RdpEventSink : IMsTscAxEvents
    {
        private readonly RdpHost owner;

        public RdpEventSink(RdpHost owner) { this.owner = owner; }

        public void OnConnecting() { }
        public void OnConnected() { owner.RaiseConnected(); }
        public void OnLoginComplete() { }
        public void OnDisconnected(int discReason) { owner.RaiseDisconnected(discReason); }
        public void OnEnterFullScreenMode() { owner.RaiseFullScreenChanged(true); }
        public void OnLeaveFullScreenMode() { owner.RaiseFullScreenChanged(false); }
        public void OnFatalError(int errorCode) { owner.RaiseFatalError(errorCode); }
        public void OnRemoteDesktopSizeChange(int width, int height) { owner.RaiseDesktopSizeChanged(width, height); }
    }

    /// <summary>
    /// Hosts the MsRdpClient9NotSafeForScripting ActiveX control without generated interop
    /// assemblies; settings are applied late-bound through <see cref="Rdp"/>.
    /// </summary>
    public sealed class RdpHost : AxHost
    {
        private const string MsRdpClient9Clsid = "8b918b82-7985-4c24-89df-c33ad2bbfbcd";

        private ConnectionPointCookie cookie;

        public event EventHandler Connected;
        public event Action<int> Disconnected;
        public event Action<int> FatalError;
        public event Action<int, int> DesktopSizeChanged;
        public event Action<bool> FullScreenChanged;

        public RdpHost() : base(MsRdpClient9Clsid) { }

        public dynamic Rdp { get { return GetOcx(); } }

        public IMsRdpExtendedSettings ExtendedSettings { get { return (IMsRdpExtendedSettings)GetOcx(); } }

        protected override void CreateSink()
        {
            try
            {
                cookie = new ConnectionPointCookie(GetOcx(), new RdpEventSink(this), typeof(IMsTscAxEvents));
            }
            catch (Exception)
            {
                cookie = null;
            }
        }

        protected override void DetachSink()
        {
            if (cookie != null)
            {
                cookie.Disconnect();
                cookie = null;
            }
        }

        internal void RaiseConnected() { if (Connected != null) Connected(this, EventArgs.Empty); }
        internal void RaiseDisconnected(int reason) { if (Disconnected != null) Disconnected(reason); }
        internal void RaiseFatalError(int code) { if (FatalError != null) FatalError(code); }
        internal void RaiseDesktopSizeChanged(int w, int h) { if (DesktopSizeChanged != null) DesktopSizeChanged(w, h); }
        internal void RaiseFullScreenChanged(bool on) { if (FullScreenChanged != null) FullScreenChanged(on); }
    }
}
