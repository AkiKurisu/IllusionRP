using System;

namespace Illusion.Rendering
{
    internal interface IPathTracingInlineResourceTable : IDisposable
    {
        int Capacity { get; }

        void SetTexture(int slot, IntPtr resource, int dxgiFormat);

        void SetBuffer(int slot, IntPtr resource, uint byteSize);

        void Clear(int slot);

        // No new work reads the slot; Clear follows once work in flight is done.
        void Retire(int slot);
    }

    internal static class PathTracingInlineBackend
    {
        private static Func<IPathTracingInlineResourceTable> _factory;

        internal static void Register(Func<IPathTracingInlineResourceTable> factory) => _factory = factory;

        // Set by a backend whose package is installed for this editor's players, even when the editor's own device can't run it
        // (a headless or D3D11 editor still generates programs and installs plugins for a D3D12 player).
        internal static bool EditorAvailable;

        public static bool IsCompiled => _factory != null || EditorAvailable;

        public static IPathTracingInlineResourceTable Create() => _factory?.Invoke();
    }
}
