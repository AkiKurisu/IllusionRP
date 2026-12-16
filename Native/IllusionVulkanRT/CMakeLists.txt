cmake_minimum_required(VERSION 3.20)
project(IllusionVulkanRT CXX)
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_VISIBILITY_PRESET hidden)
set(CMAKE_EXPORT_COMPILE_COMMANDS ON)
find_program(DXC dxc REQUIRED)
find_program(XXD xxd REQUIRED)
set(SPV ${CMAKE_BINARY_DIR}/raytest.spv)
set(SPV_H ${CMAKE_BINARY_DIR}/raytest_spv.h)
add_custom_command(OUTPUT ${SPV_H}
    COMMAND ${DXC} -spirv -T cs_6_5 -E main -fspv-target-env=vulkan1.2 -O3 ${CMAKE_SOURCE_DIR}/shaders/raytest.hlsl -Fo ${SPV}
    COMMAND ${XXD} -i -n raytest_spv ${SPV} ${SPV_H}
    DEPENDS ${CMAKE_SOURCE_DIR}/shaders/raytest.hlsl)
# No "lib" prefix: Unity preloads plugins whose file name starts with GfxPlugin.
add_library(GfxPluginIllusionVulkanRT SHARED src/plugin.cpp ${SPV_H})
set_target_properties(GfxPluginIllusionVulkanRT PROPERTIES PREFIX "")
target_include_directories(GfxPluginIllusionVulkanRT PRIVATE UnityPluginAPI ${CMAKE_BINARY_DIR})
target_compile_options(GfxPluginIllusionVulkanRT PRIVATE -Wall -Wno-missing-field-initializers)
# Static libstdc++ must stay private, or the editor binds its own C++ runtime calls to this copy and crashes on exit.
target_link_options(GfxPluginIllusionVulkanRT PRIVATE -static-libstdc++ -static-libgcc -Wl,--exclude-libs,ALL -Wl,--version-script=${CMAKE_SOURCE_DIR}/exports.map)
