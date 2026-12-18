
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

      public string[] Extensions => new[] { OutputHlslExtension, ComputeExtension };

      public GraphicsDeviceType Graphics => GraphicsDeviceType.Vulkan;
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

    public static bool IsCurrentBackendFile(string path)
    {
      foreach (string ext in CurrentBackend.Extensions)
        if (path.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
          return true;
      return false;
    }
  }
}