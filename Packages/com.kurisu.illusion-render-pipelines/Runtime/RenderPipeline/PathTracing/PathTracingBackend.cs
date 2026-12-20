
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Illusion.Rendering
{
  public class PathTracingBackend
  {

    public interface IBackend
    {
      // DXIL and SPIR-V programs can't share a registry, and a project built for both platforms holds both.
      string ResourceName { get; }
      string OutputHlslExtension { get; }
      string ComputeExtension { get; }
      string[] Extensions { get; }
      GraphicsDeviceType Graphics { get; }
    }

    public class Vulkan : IBackend
    {
      public string ResourceName => "PathTracingInlineRegistryVulkan";
      public string OutputHlslExtension { get; } = ".vk.hlsl";

      public string ComputeExtension { get; } = ".vk.compute";

      public string[] Extensions => new[] { ".spv.bytes", OutputHlslExtension, ComputeExtension };
      public GraphicsDeviceType Graphics => GraphicsDeviceType.Vulkan;
    }

    public class D3D12 : IBackend
    {
      public string ResourceName => "PathTracingInlineRegistry";

      public string OutputHlslExtension => ".hlsl";

      public string ComputeExtension => ".compute";

      public string[] Extensions => new[] { ".bytes", OutputHlslExtension, ComputeExtension };

      public GraphicsDeviceType Graphics => GraphicsDeviceType.Direct3D12;
    }

    public static IBackend _currentBackend;
    public static IBackend CurrentBackend
    {
      get
      {
        _currentBackend ??= SystemInfo.graphicsDeviceType == GraphicsDeviceType.Vulkan ? new Vulkan() : new D3D12();

        return _currentBackend;
      }
    }

#if UNITY_EDITOR
    // What this editor generates: SPIR-V on Linux and DXIL elsewhere, whichever graphics API the editor itself runs on.
    private static IBackend _generationBackend;
    public static IBackend GenerationBackend =>
      _generationBackend ??= Application.platform == RuntimePlatform.LinuxEditor ? new Vulkan() : new D3D12();
#endif

    public static bool IsCurrentBackendFile(string path) => IsBackendFile(CurrentBackend, path);

    // The D3D12 extensions are suffixes of the Vulkan ones, so Vulkan files are told apart first.
    public static bool IsBackendFile(IBackend backend, string path)
    {
      bool vulkanFile = false;
      foreach (string ext in new Vulkan().Extensions)
        vulkanFile |= path.EndsWith(ext, StringComparison.OrdinalIgnoreCase);
      if (backend is Vulkan || vulkanFile)
        return backend is Vulkan && vulkanFile;
      foreach (string ext in backend.Extensions)
        if (path.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
          return true;
      return false;
    }
  }
}