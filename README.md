<div align="center">

[![Release](https://img.shields.io/github/v/release/AkiKurisu/IllusionRP)](https://github.com/AkiKurisu/IllusionRP/releases)
[![Zhihu](https://img.shields.io/badge/知乎-AkiKurisu-0084ff?style=flat-square)](https://www.zhihu.com/people/akikurisu)
[![Bilibili](https://img.shields.io/badge/Bilibili-爱姬Kurisu-00A1D6?style=flat-square)](https://space.bilibili.com/20472331)

<img src="Documentations/images/banner.png">

Unity high-definition graphics plugin for the Universal Render Pipeline, built for high-end devices.

</div>

# Highlights

- Bring high-quality graphics to your URP Forward and Forward+ project with **one-click integration**.
- Create detailed characters with **subsurface skin scattering, dual-lobe specular, Kajiya-Kay and Marschner hair, and anisotropic fabric shading**.
- Reduce hair and material transparency sorting artifacts with **weighted blended order-independent transparency**.
- Enrich scene lighting with **Hybrid Lit materials, LTC area lights, screen-space reflections, and screen-space and precomputed radiance transfer global illumination**.
- Ground characters and reveal fine surface details with **per-object shadows, contact shadows, PCSS soft shadows, and ground-truth ambient occlusion**.
- Shape the final image with **volumetric lighting, automatic exposure, convolution bloom, and advanced tonemapping**.
- Build custom materials with **ready-to-use shaders and Amplify Shader Editor templates** integrated with IllusionRP lighting.
- Explore **ray traced global illumination, reference and realtime path tracing, DLSS Ray Reconstruction, and experimental DLSS Neural Rendering** on supported hardware, traced with **inline ray queries, Shader Execution Reordering and opacity micromaps**.
- Support **Unity 2022, Unity 2023, and Unity 6** through their respective version branches.

# Demo

<b>Sponza Demo</b> 

IllusionRP demo for the Sponza scene, open [Assets/Scenes/Sponza.unity](Assets/Scenes/Sponza.unity) for a quick preview.

![Demo](Documentations/images/sponza.png)

<b>AIChara Demo</b> 

IllusionRP was first designed to re-render game characters from @ILLUSION, open [Assets/Scenes/AIChara.unity](Assets/Scenes/AIChara.unity) for a quick preview.

![AIChara Demo](Documentations/images/aichara.png)

> [!NOTE]
> The AIChara demo assets are provided for educational use only. Commercial use is prohibited.

<b>AIChara Remaster</b> 

Remaster is WIP, stay tuned.

![AIChara Remaster](Documentations/images/aichara_remaster.png)

![Showcase](Documentations/images/showcase.png)

# Notice

Designed for <b>Forward</b> and <b>Forward+</b> rendering path, <b>Deferred</b> rendering path is not supported.

> Add new shading model in deferred rendering path need modify the URP source code, which is hard to maintain. While using forward rendering path, we can add shaders without limitations.

# Platforms

- Android (Vulkan)

- Standalone Windows (DX12)

# Version

[Unity 6.7](https://github.com/AkiKurisu/IllusionRP/tree/master)

- Unity 6.7 (URP 17.7.0)

[Unity 6.3](https://github.com/AkiKurisu/IllusionRP/tree/urp17)

- Unity 6.3 (URP 17.3.0)

[Unity 2022 and Unity 2023](https://github.com/AkiKurisu/IllusionRP/tree/urp14)

- Unity 2022.3.62f1 (URP 14.0.12)

- Unity 2023.2.22f1 (URP 16.0.6)

# Install

Use the package subpath URL in Unity Package Manager:

```text
https://github.com/AkiKurisu/IllusionRP.git?path=Packages/com.kurisu.illusion-render-pipelines
```

Ray tracing features (RTGI, path tracing and DLSS) also need the UnityRHI package:

```text
https://github.com/AkiKurisu/IllusionRP.git?path=Packages/com.kurisu.unityrhi
```

# Setup
1. Replace Post Process Data with `IllusionRPPostProcessData` in your URP renderer asset.
    ![Post Process Data](Documentations/images/post_process_data.png)
2. Add `Illusion Graphics` renderer feature in your URP renderer asset.
    ![Renderer Feature](Documentations/images/renderer_feature.png)

>[!Tip]
> For best visual experience and performance, I recommend you to enable `Depth Priming` and `Forward+` in renderer asset to use <b>Pre-Z Cluster Forward Rendering</b>.

# Features

Introduction to included rendering features.

## Skin

Support <b>Screen Space Subsurface Scattering (SSSSS)</b> ported from HDRP and fallback to <b>Spherical Gaussian Subsurface Scattering (SGSSS)</b> introduced by [Matt - Approximating Subsurface Scattering With Spherical Gaussians](https://therealmjp.github.io/posts/sss-sg/) when screen space sss is disabled.

<b>Dual Lobe Specular</b> provides a more natural skin effect.

![SSS](Documentations/images/sss.png)

## Hair

Support <b>Kajiya-Kay</b> shading model with better performance.

Support <b>Marschner</b> shading model implemented by Unreal Engine.

![Hair Shading](Documentations/images/hair_shading.png)

<b>Multipass</b> is used (opaque & transparent).

<b>OIT</b> to solve hair transparent rendering order based on NVIDIA's [Weighted Blended Order-Independent Transparency](https://jcgt.org/published/0002/02/09/).
  
## Fabric

Support <b>Anisotropy Specular</b>.

![Anisotropy](Documentations/images/anisotropy.png)

<b>Oren-Nayar</b> diffuse model.
  
<b>Sheen Scattering</b> with <b>Ashikhmin</b> (smooth) and <b>Charlie</b> (softer) model.

## Hybrid Lit

The upgraded version of `Universal Render Pipeline/Lit` shader.

Support <b>PreIntegrated Imaged Based Lighting</b> ported from HDRP.

Support all <b>Screen Space Lighting</b> features in IllusionRP.

Support <b>Order Independent Transparency</b>.

![Hybrid Lit](Documentations/images/hybrid_lit.png)

> [!TIP]
> You can directly replace the urp lit shader with `Universal Render Pipeline/Hybrid Lit` shader to get better lighting results.

## Area Lights

Support rectangular <b>Area Lights</b> with Linearly Transformed Cosines (LTC) lighting, cookies, and filtered shadows.

![Area Lights](Documentations/images/area_lights.png)

## Water

Water shader is modified from URP samples and has been converted to ASE version.

> [!TIP]
> To sample full scene color instead of `_CameraOpaqueTexture`, you need enable `requireHistoryColor` or `ScreenSpaceReflection` in `Illusion Graphics` renderer feature.

## Shadows

Support <b>Per-Object Shadow</b> based on [stalomeow/StarRailNPRShader](https://github.com/stalomeow/StarRailNPRShader) to enhance character shadow quality.

Include <b>Contact Shadows</b> ported from HDRP to capture small details.

![Contact Shadows](Documentations/images/contact_shadows.png)

Support <b>Micro Shadows</b> ported from HDRP to simulate small details embedded in the Material of a GameObject, but not in its Mesh geometry.

Support <b>Fragment Shadow Bias</b> to reduce shadow acne.

> [!Warning]
> Enable Fragment Shadow Bias will let IllusionRP shaders not compatiable with URP's built-in shader since we now apply shadow bias in receiver fragement shader instead of in caster vertex shader.

Include <b>Percentage-Closer Soft Shadow</b> from [recaeee/RecaNoMaho_P](https://github.com/recaeee/RecaNoMaho_P) for more realistic shadows.

![PCSS](Documentations/images/pcss.png)

> [!TIP]
> Percentage-Closer Soft Shadow only works for Main Light Shadow Caster and Per-Object Shadow Caster.

## Ambient Occlusion

Include <b>Ground Truth Ambient Occlusion</b> based on [bladesero/GTAO_URP](https://github.com/bladesero/GTAO_URP) and HDRP implementation.

Support <b>AO Multi-Bounce</b> and <b>Separate AO</b> for diffuse and specular lighting.

![GTAO](Documentations/images/gtao.png)

## Global Illumination

Include <b>Screen Space Reflection</b> based on [EricHu33/URP_SSR](https://github.com/EricHu33/URP_SSR) and HDRP implementation.

![SSR](Documentations/images/ssr.png)

Support 3 algorithms: <b>View Space Linear Search</b>, <b>Screen Space Linear Search</b> and <b>Hiz Search</b>.

Include <b>Precomputed Radiance Transfer Global Illumination (PRTGI)</b> based on [AKGWSB/CasualPRT](https://github.com/AKGWSB/CasualPRT) and [Global Illumination in Tom Clancy's The Division](https://mrakobes.com/Nikolay.Stefanov.GDC.2016.pdf).

Support <b>Sector Relighting</b>, <b>Camera Cascades</b> and a <b>Ray Traced Baker</b>.

![PRTGI](Documentations/images/prtgi.png)

> [!TIP]
> `PRTGI` will not affect materials that use baked lightmaps.

Support <b>Reflection Probe Normalization</b> based on Unity Adaptive Probe Volume when enable PRTGI to prevent light leaking.

![Reflection Probe Normalization](Documentations/images/reflection_normalization.png)

Include <b>Screen Space Global Illumination</b> based on [jiaozi158/UnitySSGIURP](https://github.com/jiaozi158/UnitySSGIURP) and HDRP implementation.

![SSGI](Documentations/images/ssgi.png)

> [!TIP]
> Recommend to use `PRTGI` outdoor and combine with `SSGI` indoor. 
> 
> Also, `SSGI` will not affect materials that use baked lightmaps.

![SSGI + PRTGI](Documentations/images/gi_combine.png)

Include <b>Ray Traced Global Illumination (RTGI)</b> based on [NVIDIA-RTX/RTXDI](https://github.com/NVIDIA-RTX/RTXDI) ReSTIR GI and denoised by [NVIDIA-RTX/NRD](https://github.com/NVIDIA-RTX/NRD).

Support <b>Performance</b> mode with one-bounce lighting, and <b>Quality</b> mode with multi-bounce lighting from a [NVIDIA-RTX/SHARC](https://github.com/NVIDIA-RTX/SHARC) radiance cache.

![RTGI](Documentations/images/rtgi.png)

> [!NOTE]
> `RTGI` requires Direct3D 12 and a GPU with ray tracing support.

## Post Processing

Include <b>Automatic Exposure</b> ported from HDRP.

![Exposure](Documentations/images/exposure.png)

Include <b>Convolution Bloom</b> from [StellarWarp/High-Performance-Convolution-Bloom-On-Unity](https://github.com/StellarWarp/High-Performance-Convolution-Bloom-On-Unity). 

![Bloom](Documentations/images/bloom.png)

Include <b>Volumetric Light</b> from [CristianQiu/Unity-URP-Volumetric-Light](https://github.com/CristianQiu/Unity-URP-Volumetric-Light).

![Volumetric Light](Documentations/images/volumetric_light.png)

Include <b>Advanced Tonemapping</b> with two kinds: 

<b>Gran-Turismo</b> from [yaoling1997/GT-ToneMapping](https://github.com/yaoling1997/GT-ToneMapping) better for anime characters.

<b>Filmic ACES</b> from Unreal Engine which is more artist friendly.

![Tonemapping](Documentations/images/tonemapping.png)

> [!NOTE]
> Advanced Tonemapping only works in `High Dynamic Range` grading mode.

## Path Tracing

Include <b>Path Tracing</b> based on [NVIDIA-RTX/RTXPT](https://github.com/NVIDIA-RTX/RTXPT) and [Kuan-Mi/UnityPathTracing](https://github.com/Kuan-Mi/UnityPathTracing), with <b>Reference</b> and <b>Realtime</b> (DLSS Ray Reconstruction) modes.

![Path Tracing](Documentations/images/path_tracing.png)

## Ray Tracing

RTGI and path tracing use <b>Inline Ray Queries</b> with bindless material evaluation, so their cost does not grow with the number of instances in the scene.

Support <b>Shader Execution Reordering (SER)</b> on supported NVIDIA GPUs.

Support <b>Opacity Micromaps (OMM)</b> to speed up rays through alpha-tested foliage.

> [!NOTE]
> Ray tracing requires Direct3D 12 and a GPU with ray tracing support.

## Neural Rendering

Include DLSS Neural Rendering integration based on [Kuan-Mi/UnityDLSSNR](https://github.com/Kuan-Mi/UnityDLSSNR).

![DLSS Neural Rendering](Documentations/images/dlss_neural_rendering.png)

> [!NOTE]
>  `nvngx_dlssnr.dll` is not included. 
> 
> See [Experimental DLSS Neural Rendering](Documentations/DLSSNeuralRendering.md) for setup and limitations.

# Debugging

Recommended to install [Ceres](https://github.com/AkiKurisu/Ceres) to use Unreal-like console variables for debugging rendering features.

> Install from git URL `https://github.com/AkiKurisu/Ceres.git?path=Packages/com.kurisu.ceres`

![Console Variable](Documentations/images/console_variables.png)

`Ceres` also provides a Data-Driven Dynamic Volume Provider to support configuring volume profile per-platform.

![Dynamic Volume](Documentations/images/dynamic_volume.png)

# Documents

[Shaders](Documentations/Shaders.md)

[Lighting](Documentations/Lighting.md)

[Post-Processing](Documentations/PostProcessing.md)

[Render Pipeline](Documentations/RenderPipeline.md)

[Optimization](Documentations/Optimization.md)

# Contribution

See [Contributing](CONTRIBUTING) for more details.

# Credits

Thanks to the following great works and articles.

Skin: Lee Perry-Smith head from [InfiniteScan](https://github.com/keijiro/InfiniteScan), with textures from [three.js](https://github.com/mrdoob/three.js/tree/dev/examples/models/gltf/LeePerrySmith) ([CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)).

Hair: [hair33.png by OwlishMedia](https://opengameart.org/content/hair-alphas-for-days-hair33png) ([CC0](https://creativecommons.org/publicdomain/zero/1.0/)).

[Kuan-Mi/UnityDLSSNR](https://github.com/Kuan-Mi/UnityDLSSNR)

[Kuan-Mi/UnityPathTracing](https://github.com/Kuan-Mi/UnityPathTracing)

[NVIDIA-RTX/RTXPT](https://github.com/NVIDIA-RTX/RTXPT)

[NVIDIA-RTX/RTXDI](https://github.com/NVIDIA-RTX/RTXDI)

[NVIDIA-RTX/NRD](https://github.com/NVIDIA-RTX/NRD)

[NVIDIA-RTX/SHARC](https://github.com/NVIDIA-RTX/SHARC)

[bladesero/GTAO_URP](https://github.com/bladesero/GTAO_URP)

[stalomeow/StarRailNPRShader](https://github.com/stalomeow/StarRailNPRShader)

[ecidevilin/KhaosLWRP](https://github.com/ecidevilin/KhaosLWRP)

[EricHu33/URP_SSR](https://github.com/EricHu33/URP_SSR)

[AKGWSB/CasualPRT](https://github.com/AKGWSB/CasualPRT)

[Ubisoft Massive - Global Illumination in Tom Clancy's The Division](https://mrakobes.com/Nikolay.Stefanov.GDC.2016.pdf)

[HigashiSan/Weighted-Blended-OIT-in-Unity-URP](https://github.com/HigashiSan/Weighted-Blended-OIT-in-Unity-URP)

[Unity-Technologies/Graphics](https://github.com/Unity-Technologies/Graphics)

[Unity-Technologies/shading-rate-demo](https://github.com/Unity-Technologies/shading-rate-demo)

[yaoling1997/GT-ToneMapping](https://github.com/yaoling1997/GT-ToneMapping)

[StellarWarp/High-Performance-Convolution-Bloom-On-Unity](https://github.com/StellarWarp/High-Performance-Convolution-Bloom-On-Unity)

[CristianQiu/Unity-URP-Volumetric-Light](https://github.com/CristianQiu/Unity-URP-Volumetric-Light)

[recaeee/RecaNoMaho_P](https://github.com/recaeee/RecaNoMaho_P)

[jiaozi158/UnitySSGIURP](https://github.com/jiaozi158/UnitySSGIURP)

[Matt - Approximating Subsurface Scattering With Spherical Gaussians](https://therealmjp.github.io/posts/sss-sg/)

[傻头傻脑亚古兽 - Unity实现SSS皮肤次表面散射](https://zhuanlan.zhihu.com/p/583108480)

[jplee - Extra technique for Skin shader by URP](https://leegoonz.blog/2020/08/24/dual-lobe-for-skin-shader-by-urp/)

[jplee - UE4 ACES Tone mapping port URP](https://leegoonz.blog/2021/09/03/ue4-aces-tone-mapping-port-urp/)

[Naughty Dog - The Process of Creating Volumetric-based Materials in Uncharted 4](https://advances.realtimerendering.com/s2016/The%20Process%20of%20Creating%20Volumetric-based%20Materials%20in%20Uncharted%204.pptx)

[NVIDIA - Weighted Blended Order-Independent Transparency](https://jcgt.org/published/0002/02/09/)

[Casual Effects - Weighted, Blended Order-Independent Transparency](http://casual-effects.blogspot.com/2014/03/weighted-blended-order-independent.html)

[ZZNEWCLEAR13 - 在URP的片元着色器中应用阴影偏移](https://zznewclear13.github.io/posts/unity-urp-apply-shadow-bias-in-fragment-shader/)

# Articles

Technical articles related to IllusionRP.

[如何在Unity URP中让头发渲染更丝滑](https://zhuanlan.zhihu.com/p/1907549925065070387)

[UPR Screen Space Reflection实践](https://zhuanlan.zhihu.com/p/1912828657585590857)

[Unity预计算辐照度全局光照PRTGI实践与拓展（上）](https://zhuanlan.zhihu.com/p/1957857268528834096)

[Unity预计算辐照度全局光照PRTGI实践与拓展（下）](https://zhuanlan.zhihu.com/p/1957865115991908586)

[IllusionRP：Unity URP高质量渲染开发实践](https://zhuanlan.zhihu.com/p/1978425877839761874)

[IllusionRP: Unity6 RenderGraph升级实践](https://zhuanlan.zhihu.com/p/1998803666082240429)

[IllusionRP: Unity URP实时光线/路径追踪实践](https://zhuanlan.zhihu.com/p/2107631742660232999)

# License

Licensed under the Unity Companion License for Unity-dependent projects--see [Unity Companion License](http://www.unity3d.com/legal/licenses/Unity_Companion_License).

Unless expressly provided otherwise, the Software under this license is made available strictly on an "AS IS" BASIS WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED. Please review the license for details on these and other terms and conditions.

For integrated third-party code, please refer to their licenses included in the package.
