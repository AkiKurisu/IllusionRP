// Vulkan inline ray tracing spike for Unity: enables RT on Unity's own device through IUnityGraphicsVulkan
// interception, builds BLAS/TLAS from Unity mesh buffers and dispatches a ray query compute shader.
#define VK_NO_PROTOTYPES
#include <vulkan/vulkan.h>
#include "IUnityInterface.h"
#include "IUnityGraphics.h"
#include "IUnityGraphicsVulkan.h"
#include "IUnityLog.h"
#include <algorithm>
#include <atomic>
#include <cstdarg>
#include <cstdlib>
#include <memory>
#include <cstdio>
#include <cstring>
#include <mutex>
#include <string>
#include <unordered_map>
#include <unordered_set>
#include <vector>
#include "raytest_spv.h"

namespace
{
enum : uint32_t
{
    S_Loaded = 1, S_InterceptRegistered = 2, S_InitCallback = 4, S_InstanceHooked = 8, S_DeviceHooked = 16,
    S_RtEnabled = 32, S_DeviceReady = 64, S_PipelineReady = 128, S_Traced = 256
};

IUnityInterfaces* g_Unity;
IUnityGraphics* g_Gfx;
IUnityGraphicsVulkan* g_Vk;
IUnityLog* g_Log;
uint32_t g_Status;
int g_EventId, g_BuildEventId, g_ArmEventId;
uint64_t g_TraceCount;
std::string g_Error;
std::mutex g_LogLock;

void Log(bool error, const char* fmt, ...)
{
    char buf[4096];
    va_list a;
    va_start(a, fmt);
    vsnprintf(buf, sizeof buf, fmt, a);
    va_end(a);
    std::lock_guard lock(g_LogLock);
    if (error) g_Error = buf;
    if (FILE* f = fopen("Logs/IllusionVulkanRT.log", "a")) { fprintf(f, "%s%s\n", error ? "ERROR " : "", buf); fclose(f); }
    if (g_Log) g_Log->Log(error ? kUnityLogTypeError : kUnityLogTypeLog, buf, "IllusionVulkanRT", 0);
}

// ---------------------------------------------------------------- interception

PFN_vkGetInstanceProcAddr realGIPA;
PFN_vkGetDeviceProcAddr realGDPA;
PFN_vkCreateInstance realCreateInstance;
PFN_vkCreateDevice realCreateDevice;
PFN_vkCreateBuffer realCreateBuffer;
PFN_vkAllocateMemory realAllocateMemory;
VkInstance g_Instance;
VkPhysicalDevice g_Phys;
VkDevice g_Device;
bool g_Rt;

// Unity resolves device functions through vkGetInstanceProcAddr, so the real vkGetDeviceProcAddr may not be fetched yet.
PFN_vkVoidFunction RealDeviceFunction(VkDevice d, const char* name)
{
    if (!realGDPA) realGDPA = (PFN_vkGetDeviceProcAddr)realGIPA(g_Instance, "vkGetDeviceProcAddr");
    return realGDPA(d, name);
}

template<class T> T* FindInChain(const void* chain, VkStructureType type)
{
    for (auto* b = static_cast<const VkBaseInStructure*>(chain); b; b = b->pNext)
        if (b->sType == type) return reinterpret_cast<T*>(const_cast<VkBaseInStructure*>(b));
    return nullptr;
}

VKAPI_ATTR VkResult VKAPI_CALL HookCreateInstance(const VkInstanceCreateInfo* ci, const VkAllocationCallbacks* alloc, VkInstance* out)
{
    VkInstanceCreateInfo c = *ci;
    VkApplicationInfo app{VK_STRUCTURE_TYPE_APPLICATION_INFO};
    if (ci->pApplicationInfo) app = *ci->pApplicationInfo;
    uint32_t requested = app.apiVersion;
    if (app.apiVersion < VK_API_VERSION_1_2) app.apiVersion = VK_API_VERSION_1_2;
    c.pApplicationInfo = &app;
    VkResult r = realCreateInstance(&c, alloc, out);
    Log(false, "vkCreateInstance: Unity asked for %u.%u, using %u.%u -> %d", VK_API_VERSION_MAJOR(requested), VK_API_VERSION_MINOR(requested),
        VK_API_VERSION_MAJOR(app.apiVersion), VK_API_VERSION_MINOR(app.apiVersion), r);
    if (r == VK_SUCCESS) { g_Instance = *out; g_Status |= S_InstanceHooked; }
    return r;
}

VkPhysicalDeviceAccelerationStructureFeaturesKHR g_AddAs{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_ACCELERATION_STRUCTURE_FEATURES_KHR};
VkPhysicalDeviceRayQueryFeaturesKHR g_AddRq{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_RAY_QUERY_FEATURES_KHR};
VkPhysicalDeviceBufferDeviceAddressFeatures g_AddBda{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_BUFFER_DEVICE_ADDRESS_FEATURES};
VkPhysicalDeviceScalarBlockLayoutFeatures g_AddScalar{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_SCALAR_BLOCK_LAYOUT_FEATURES};
VkPhysicalDeviceShaderFloat16Int8Features g_AddF16{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_SHADER_FLOAT16_INT8_FEATURES};
VkPhysicalDevice16BitStorageFeatures g_Add16{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_16BIT_STORAGE_FEATURES};
VkPhysicalDeviceDescriptorIndexingFeatures g_AddDi{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_DESCRIPTOR_INDEXING_FEATURES};
std::vector<const char*> g_DeviceExtensions;

VKAPI_ATTR VkResult VKAPI_CALL HookCreateDevice(VkPhysicalDevice pd, const VkDeviceCreateInfo* ci, const VkAllocationCallbacks* alloc, VkDevice* out)
{
    g_Status |= S_DeviceHooked;
    if (!realCreateDevice) realCreateDevice = (PFN_vkCreateDevice)realGIPA(g_Instance, "vkCreateDevice");
    auto getFeatures2 = (PFN_vkGetPhysicalDeviceFeatures2)realGIPA(g_Instance, "vkGetPhysicalDeviceFeatures2");
    auto enumExtensions = (PFN_vkEnumerateDeviceExtensionProperties)realGIPA(g_Instance, "vkEnumerateDeviceExtensionProperties");
    auto getProps = (PFN_vkGetPhysicalDeviceProperties)realGIPA(g_Instance, "vkGetPhysicalDeviceProperties");

    std::string list;
    for (uint32_t i = 0; i < ci->enabledExtensionCount; i++) (list += ci->ppEnabledExtensionNames[i]) += ' ';
    Log(false, "Unity device extensions: %s", list.c_str());
    list.clear();
    for (auto* b = static_cast<const VkBaseInStructure*>(ci->pNext); b; b = b->pNext) (list += std::to_string(b->sType)) += ' ';
    Log(false, "Unity device pNext sTypes: %s (pEnabledFeatures %s)", list.c_str(), ci->pEnabledFeatures ? "set" : "null");

    uint32_t count = 0;
    enumExtensions(pd, nullptr, &count, nullptr);
    std::vector<VkExtensionProperties> available(count);
    enumExtensions(pd, nullptr, &count, available.data());
    auto supported = [&](const char* name) { for (auto& e : available) if (!strcmp(e.extensionName, name)) return true; return false; };

    VkPhysicalDeviceRayQueryFeaturesKHR qRq{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_RAY_QUERY_FEATURES_KHR};
    VkPhysicalDeviceAccelerationStructureFeaturesKHR qAs{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_ACCELERATION_STRUCTURE_FEATURES_KHR, &qRq};
    VkPhysicalDeviceVulkan12Features q12{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES, &qAs};
    VkPhysicalDeviceVulkan11Features q11{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_1_FEATURES, &q12};
    VkPhysicalDeviceFeatures2 q{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_FEATURES_2, &q11};
    getFeatures2(pd, &q);
    VkPhysicalDeviceProperties props;
    getProps(pd, &props);

    const char* needed[] = {VK_KHR_ACCELERATION_STRUCTURE_EXTENSION_NAME, VK_KHR_RAY_QUERY_EXTENSION_NAME, VK_KHR_DEFERRED_HOST_OPERATIONS_EXTENSION_NAME};
    bool ok = props.apiVersion >= VK_API_VERSION_1_2 && q12.bufferDeviceAddress && qAs.accelerationStructure && qRq.rayQuery;
    for (const char* e : needed) ok = ok && supported(e);
    if (!ok)
    {
        Log(true, "%s: no ray query support (api %u.%u, bda %d, as %d, rq %d)", props.deviceName, VK_API_VERSION_MAJOR(props.apiVersion),
            VK_API_VERSION_MINOR(props.apiVersion), q12.bufferDeviceAddress, qAs.accelerationStructure, qRq.rayQuery);
        return realCreateDevice(pd, ci, alloc, out);
    }

    VkDeviceCreateInfo c = *ci;
    g_DeviceExtensions.assign(ci->ppEnabledExtensionNames, ci->ppEnabledExtensionNames + ci->enabledExtensionCount);
    for (const char* e : needed)
    {
        bool present = false;
        for (const char* have : g_DeviceExtensions) present = present || !strcmp(have, e);
        if (!present) g_DeviceExtensions.push_back(e);
    }
    c.enabledExtensionCount = (uint32_t)g_DeviceExtensions.size();
    c.ppEnabledExtensionNames = g_DeviceExtensions.data();

    // Unity's chain is const; existing feature structs are patched in place, missing ones are prepended.
    const void* head = ci->pNext;
    // IllusionRP's programs read D3D-packed structured buffers (scalar layout) and some use 16-bit types.
    if (ci->pEnabledFeatures)
    {
        auto* f = const_cast<VkPhysicalDeviceFeatures*>(ci->pEnabledFeatures);
        f->shaderInt16 |= q.features.shaderInt16;
        // The generator compiles storage images without a declared format (-fspv-use-unknown-image-format).
        f->shaderStorageImageReadWithoutFormat |= q.features.shaderStorageImageReadWithoutFormat;
        f->shaderStorageImageWriteWithoutFormat |= q.features.shaderStorageImageWriteWithoutFormat;
    }
    // Individual feature structs are only allowed without the Vulkan11/12 aggregates (which Unity doesn't use).
    bool aggregates = FindInChain<VkPhysicalDeviceVulkan12Features>(head, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES) ||
        FindInChain<VkPhysicalDeviceVulkan11Features>(head, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_1_FEATURES);
    if (aggregates) Log(true, "Unity's device uses Vulkan11/12 feature structs; scalar layout and 16-bit features are not enabled");
    else if (auto* sb = FindInChain<VkPhysicalDeviceScalarBlockLayoutFeatures>(head, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_SCALAR_BLOCK_LAYOUT_FEATURES))
        sb->scalarBlockLayout |= q12.scalarBlockLayout;
    else { g_AddScalar.pNext = const_cast<void*>(head); g_AddScalar.scalarBlockLayout = q12.scalarBlockLayout; head = &g_AddScalar; }
    if (aggregates) {}
    else if (auto* f16 = FindInChain<VkPhysicalDeviceShaderFloat16Int8Features>(head, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_SHADER_FLOAT16_INT8_FEATURES))
        f16->shaderFloat16 |= q12.shaderFloat16;
    else { g_AddF16.pNext = const_cast<void*>(head); g_AddF16.shaderFloat16 = q12.shaderFloat16; head = &g_AddF16; }
    if (aggregates) {}
    else if (auto* s16 = FindInChain<VkPhysicalDevice16BitStorageFeatures>(head, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_16BIT_STORAGE_FEATURES))
    {
        s16->storageBuffer16BitAccess |= q11.storageBuffer16BitAccess;
        s16->uniformAndStorageBuffer16BitAccess |= q11.uniformAndStorageBuffer16BitAccess;
    }
    else
    {
        g_Add16.pNext = const_cast<void*>(head);
        g_Add16.storageBuffer16BitAccess = q11.storageBuffer16BitAccess;
        g_Add16.uniformAndStorageBuffer16BitAccess = q11.uniformAndStorageBuffer16BitAccess;
        head = &g_Add16;
    }
    if (auto* v12 = FindInChain<VkPhysicalDeviceVulkan12Features>(head, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES))
    {
        v12->bufferDeviceAddress = VK_TRUE;
        v12->scalarBlockLayout |= q12.scalarBlockLayout;
        v12->shaderFloat16 |= q12.shaderFloat16;
        v12->descriptorIndexing |= q12.descriptorIndexing;
        v12->runtimeDescriptorArray |= q12.runtimeDescriptorArray;
        v12->descriptorBindingPartiallyBound |= q12.descriptorBindingPartiallyBound;
        v12->descriptorBindingVariableDescriptorCount |= q12.descriptorBindingVariableDescriptorCount;
        v12->descriptorBindingSampledImageUpdateAfterBind |= q12.descriptorBindingSampledImageUpdateAfterBind;
        v12->shaderSampledImageArrayNonUniformIndexing |= q12.shaderSampledImageArrayNonUniformIndexing;
        v12->shaderStorageBufferArrayNonUniformIndexing |= q12.shaderStorageBufferArrayNonUniformIndexing;
        v12->descriptorBindingStorageBufferUpdateAfterBind |= q12.descriptorBindingStorageBufferUpdateAfterBind;
        v12->descriptorBindingUpdateUnusedWhilePending |= q12.descriptorBindingUpdateUnusedWhilePending;
    }
    else
    {
        if (auto* bda = FindInChain<VkPhysicalDeviceBufferDeviceAddressFeatures>(head, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_BUFFER_DEVICE_ADDRESS_FEATURES))
            bda->bufferDeviceAddress = VK_TRUE;
        else { g_AddBda.pNext = const_cast<void*>(head); g_AddBda.bufferDeviceAddress = VK_TRUE; head = &g_AddBda; }
        auto* di = FindInChain<VkPhysicalDeviceDescriptorIndexingFeatures>(head, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_DESCRIPTOR_INDEXING_FEATURES);
        if (!di) { g_AddDi.pNext = const_cast<void*>(head); head = di = &g_AddDi; }
        di->runtimeDescriptorArray |= q12.runtimeDescriptorArray;
        di->descriptorBindingPartiallyBound |= q12.descriptorBindingPartiallyBound;
        di->descriptorBindingVariableDescriptorCount |= q12.descriptorBindingVariableDescriptorCount;
        di->descriptorBindingSampledImageUpdateAfterBind |= q12.descriptorBindingSampledImageUpdateAfterBind;
        di->shaderSampledImageArrayNonUniformIndexing |= q12.shaderSampledImageArrayNonUniformIndexing;
        di->shaderStorageBufferArrayNonUniformIndexing |= q12.shaderStorageBufferArrayNonUniformIndexing;
        di->descriptorBindingStorageBufferUpdateAfterBind |= q12.descriptorBindingStorageBufferUpdateAfterBind;
        di->descriptorBindingUpdateUnusedWhilePending |= q12.descriptorBindingUpdateUnusedWhilePending;
    }
    if (auto* as = FindInChain<VkPhysicalDeviceAccelerationStructureFeaturesKHR>(head, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_ACCELERATION_STRUCTURE_FEATURES_KHR))
        as->accelerationStructure = VK_TRUE;
    else { g_AddAs.pNext = const_cast<void*>(head); g_AddAs.accelerationStructure = VK_TRUE; head = &g_AddAs; }
    if (auto* rq = FindInChain<VkPhysicalDeviceRayQueryFeaturesKHR>(head, VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_RAY_QUERY_FEATURES_KHR))
        rq->rayQuery = VK_TRUE;
    else { g_AddRq.pNext = const_cast<void*>(head); g_AddRq.rayQuery = VK_TRUE; head = &g_AddRq; }
    c.pNext = head;

    VkResult r = realCreateDevice(pd, &c, alloc, out);
    Log(r != VK_SUCCESS, "vkCreateDevice with ray query on %s -> %d", props.deviceName, r);
    if (r != VK_SUCCESS)
        return realCreateDevice(pd, ci, alloc, out);
    g_Device = *out;
    g_Phys = pd;
    g_Rt = true;
    g_Status |= S_RtEnabled;
    return r;
}

// Every buffer gets device addresses and can feed an acceleration structure build, so Unity's mesh buffers are usable as-is.
VKAPI_ATTR VkResult VKAPI_CALL HookCreateBuffer(VkDevice d, const VkBufferCreateInfo* ci, const VkAllocationCallbacks* alloc, VkBuffer* out)
{
    if (!realCreateBuffer) realCreateBuffer = (PFN_vkCreateBuffer)RealDeviceFunction(d, "vkCreateBuffer");
    if (!g_Rt) return realCreateBuffer(d, ci, alloc, out);
    VkBufferCreateInfo c = *ci;
    c.usage |= VK_BUFFER_USAGE_SHADER_DEVICE_ADDRESS_BIT | VK_BUFFER_USAGE_ACCELERATION_STRUCTURE_BUILD_INPUT_READ_ONLY_BIT_KHR;
    // Mesh buffers are also read as raw buffers through the resource table.
    if (c.usage & (VK_BUFFER_USAGE_VERTEX_BUFFER_BIT | VK_BUFFER_USAGE_INDEX_BUFFER_BIT)) c.usage |= VK_BUFFER_USAGE_STORAGE_BUFFER_BIT;
    return realCreateBuffer(d, &c, alloc, out);
}

VKAPI_ATTR VkResult VKAPI_CALL HookAllocateMemory(VkDevice d, const VkMemoryAllocateInfo* ai, const VkAllocationCallbacks* alloc, VkDeviceMemory* out)
{
    if (!realAllocateMemory) realAllocateMemory = (PFN_vkAllocateMemory)RealDeviceFunction(d, "vkAllocateMemory");
    if (!g_Rt) return realAllocateMemory(d, ai, alloc, out);
    VkMemoryAllocateInfo c = *ai;
    VkMemoryAllocateFlagsInfo flags{VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_FLAGS_INFO};
    if (auto* f = FindInChain<VkMemoryAllocateFlagsInfo>(ai->pNext, VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_FLAGS_INFO))
        f->flags |= VK_MEMORY_ALLOCATE_DEVICE_ADDRESS_BIT;
    else { flags.pNext = ai->pNext; flags.flags = VK_MEMORY_ALLOCATE_DEVICE_ADDRESS_BIT; c.pNext = &flags; }
    return realAllocateMemory(d, &c, alloc, out);
}

VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL HookGDPA(VkDevice d, const char* name);
VKAPI_ATTR VkResult VKAPI_CALL HookCreateShaderModule(VkDevice, const VkShaderModuleCreateInfo*, const VkAllocationCallbacks*, VkShaderModule*);
VKAPI_ATTR VkResult VKAPI_CALL HookCreateComputePipelines(VkDevice, VkPipelineCache, uint32_t, const VkComputePipelineCreateInfo*,
    const VkAllocationCallbacks*, VkPipeline*);
VKAPI_ATTR VkResult VKAPI_CALL HookCreatePipelineLayout(VkDevice, const VkPipelineLayoutCreateInfo*, const VkAllocationCallbacks*, VkPipelineLayout*);
VKAPI_ATTR VkResult VKAPI_CALL HookCreateDescriptorSetLayout(VkDevice, const VkDescriptorSetLayoutCreateInfo*, const VkAllocationCallbacks*,
    VkDescriptorSetLayout*);
VKAPI_ATTR void VKAPI_CALL HookCmdBindPipeline(VkCommandBuffer, VkPipelineBindPoint, VkPipeline);
VKAPI_ATTR void VKAPI_CALL HookCmdDispatch(VkCommandBuffer, uint32_t, uint32_t, uint32_t);

PFN_vkVoidFunction Override(const char* name)
{
    if (!strcmp(name, "vkCreateShaderModule")) return (PFN_vkVoidFunction)HookCreateShaderModule;
    if (!strcmp(name, "vkCreateComputePipelines")) return (PFN_vkVoidFunction)HookCreateComputePipelines;
    if (!strcmp(name, "vkCreatePipelineLayout")) return (PFN_vkVoidFunction)HookCreatePipelineLayout;
    if (!strcmp(name, "vkCreateDescriptorSetLayout")) return (PFN_vkVoidFunction)HookCreateDescriptorSetLayout;
    if (!strcmp(name, "vkCmdBindPipeline")) return (PFN_vkVoidFunction)HookCmdBindPipeline;
    if (!strcmp(name, "vkCmdDispatch")) return (PFN_vkVoidFunction)HookCmdDispatch;
    if (!strcmp(name, "vkCreateInstance")) return (PFN_vkVoidFunction)HookCreateInstance;
    if (!strcmp(name, "vkCreateDevice")) return (PFN_vkVoidFunction)HookCreateDevice;
    if (!strcmp(name, "vkCreateBuffer")) return (PFN_vkVoidFunction)HookCreateBuffer;
    if (!strcmp(name, "vkAllocateMemory")) return (PFN_vkVoidFunction)HookAllocateMemory;
    if (!strcmp(name, "vkGetDeviceProcAddr")) return (PFN_vkVoidFunction)HookGDPA;
    return nullptr;
}

VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL HookGIPA(VkInstance instance, const char* name)
{
    if (!strcmp(name, "vkGetInstanceProcAddr")) return (PFN_vkVoidFunction)HookGIPA;
    if (auto f = Override(name)) return f;
    return realGIPA(instance, name);
}

VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL HookGDPA(VkDevice d, const char* name)
{
    if (strcmp(name, "vkCreateInstance") && strcmp(name, "vkCreateDevice"))
        if (auto f = Override(name)) return f;
    return RealDeviceFunction(d, name);
}

PFN_vkGetInstanceProcAddr UNITY_INTERFACE_API InitCallback(PFN_vkGetInstanceProcAddr gipa, void*)
{
    realGIPA = gipa;
    realCreateInstance = (PFN_vkCreateInstance)gipa(nullptr, "vkCreateInstance");
    g_Status |= S_InitCallback;
    Log(false, "Vulkan initialization intercepted");
    return HookGIPA;
}

// ---------------------------------------------------------------- runtime

#define DEVICE_FUNCTIONS(X) \
    X(vkGetBufferDeviceAddress) X(vkDestroyBuffer) X(vkGetBufferMemoryRequirements) X(vkBindBufferMemory) X(vkMapMemory) \
    X(vkCreateImageView) X(vkCreateDescriptorSetLayout) X(vkCreatePipelineLayout) X(vkCreateShaderModule) X(vkCreateComputePipelines) \
    X(vkCreateDescriptorPool) X(vkAllocateDescriptorSets) X(vkUpdateDescriptorSets) X(vkCmdBindPipeline) X(vkCmdBindDescriptorSets) \
    X(vkCmdPushConstants) X(vkCmdDispatch) X(vkCmdPipelineBarrier) X(vkCreateAccelerationStructureKHR) \
    X(vkGetAccelerationStructureBuildSizesKHR) X(vkCmdBuildAccelerationStructuresKHR) X(vkGetAccelerationStructureDeviceAddressKHR)
#define DECLARE(n) PFN_##n n;
DEVICE_FUNCTIONS(DECLARE)

VkPhysicalDeviceMemoryProperties g_MemoryProps;
VkDeviceSize g_ScratchAlignment = 256;

struct Buffer
{
    VkBuffer buffer = VK_NULL_HANDLE;
    VkDeviceMemory memory = VK_NULL_HANDLE;
    VkDeviceAddress address = 0;
    void* mapped = nullptr;
};

struct Accel
{
    Buffer storage;
    VkAccelerationStructureKHR handle = VK_NULL_HANDLE;
    VkDeviceAddress address = 0;
};

VkDeviceAddress AddressOf(VkBuffer b)
{
    VkBufferDeviceAddressInfo info{VK_STRUCTURE_TYPE_BUFFER_DEVICE_ADDRESS_INFO, nullptr, b};
    return vkGetBufferDeviceAddress(g_Device, &info);
}

bool MakeBuffer(VkDeviceSize size, VkBufferUsageFlags usage, bool host, Buffer& out)
{
    VkBufferCreateInfo ci{VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO};
    ci.size = size;
    ci.usage = usage | VK_BUFFER_USAGE_SHADER_DEVICE_ADDRESS_BIT;
    if (realCreateBuffer(g_Device, &ci, nullptr, &out.buffer) != VK_SUCCESS) return false;
    VkMemoryRequirements req;
    vkGetBufferMemoryRequirements(g_Device, out.buffer, &req);
    VkMemoryPropertyFlags want = host ? VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT : VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT;
    uint32_t type = UINT32_MAX;
    for (uint32_t i = 0; i < g_MemoryProps.memoryTypeCount && type == UINT32_MAX; i++)
        if ((req.memoryTypeBits & (1u << i)) && (g_MemoryProps.memoryTypes[i].propertyFlags & want) == want) type = i;
    if (type == UINT32_MAX) return false;
    VkMemoryAllocateFlagsInfo flags{VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_FLAGS_INFO, nullptr, VK_MEMORY_ALLOCATE_DEVICE_ADDRESS_BIT};
    VkMemoryAllocateInfo ai{VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO, &flags, req.size, type};
    if (realAllocateMemory(g_Device, &ai, nullptr, &out.memory) != VK_SUCCESS) return false;
    vkBindBufferMemory(g_Device, out.buffer, out.memory, 0);
    if (host) vkMapMemory(g_Device, out.memory, 0, VK_WHOLE_SIZE, 0, &out.mapped);
    out.address = AddressOf(out.buffer);
    return true;
}

bool MakeAccel(VkDeviceSize size, VkAccelerationStructureTypeKHR type, Accel& out)
{
    if (!MakeBuffer(size, VK_BUFFER_USAGE_ACCELERATION_STRUCTURE_STORAGE_BIT_KHR, false, out.storage)) return false;
    VkAccelerationStructureCreateInfoKHR ci{VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_CREATE_INFO_KHR};
    ci.buffer = out.storage.buffer;
    ci.size = size;
    ci.type = type;
    if (vkCreateAccelerationStructureKHR(g_Device, &ci, nullptr, &out.handle) != VK_SUCCESS) return false;
    VkAccelerationStructureDeviceAddressInfoKHR ai{VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_DEVICE_ADDRESS_INFO_KHR, nullptr, out.handle};
    out.address = vkGetAccelerationStructureDeviceAddressKHR(g_Device, &ai);
    return true;
}

VkDeviceAddress AlignUp(VkDeviceAddress a, VkDeviceSize alignment) { return (a + alignment - 1) & ~(alignment - 1); }

// Scene description from C#. Must match VulkanPathTracing.cs and VulkanRTSpike.cs.
struct MeshDesc
{
    void* vertexBuffer;
    void* indexBuffer;
    uint32_t vertexCount, stride, positionOffset, index32, firstGeometry, geometryCount;
};
struct GeometryDesc
{
    uint32_t indexStart, indexCount, baseVertex, opaque;
};
struct InstanceDesc
{
    float transform[12];
    uint32_t mesh, customIndex, mask, flags;
};
// The spike's own trace: target and camera only.
struct TraceDesc
{
    void* targetTexture;
    void* targetRenderBuffer;
    uint32_t width, height;
    float camPos[4], camFwd[4], camRight[4], camUp[4], lightDir[4];
};
struct PushConstants
{
    float camPos[4], camFwd[4], camRight[4], camUp[4], lightDir[4];
    uint32_t width, height, pad[2];
};
struct SceneDesc
{
    std::vector<MeshDesc> meshes;
    std::vector<GeometryDesc> geometries;
    std::vector<InstanceDesc> instances;
};
constexpr uint32_t kMaxInstances = 16384, kSlots = 4, kTableSize = 65536, kSizeRing = 256, kSizeStride = 256;

std::mutex g_SceneLock;
SceneDesc g_Scene;

// Resource table writes queue up until the next build event, where Unity's resources can be accessed.
struct TableWrite
{
    int slot;
    int kind; // 0 texture, 1 buffer, 2 clear
    void* resource;
};
std::vector<TableWrite> g_TableWrites;

struct Slot
{
    Accel tlas;
    Buffer scratch, instances;
    VkDescriptorSet set = VK_NULL_HANDLE;
};

VkDescriptorSetLayout g_SetLayout, g_ExtraLayout, g_TableLayout;
VkDescriptorSet g_ExtraSets[kSlots], g_CurrentExtra, g_TableSet;
VkPipelineLayout g_PipelineLayout;
VkPipeline g_Pipeline;
Slot g_Slots[kSlots];
Buffer g_SizeRing;
uint32_t g_SizeIndex;
uint64_t g_Frame;
std::unordered_map<uint64_t, Accel> g_Blas;
std::vector<Buffer> g_Garbage;
std::unordered_map<uint64_t, VkImageView> g_Views;

bool EnsurePipeline()
{
    if (g_Pipeline) return true;
    VkDescriptorSetLayoutBinding bindings[2] = {
        {0, VK_DESCRIPTOR_TYPE_ACCELERATION_STRUCTURE_KHR, 1, VK_SHADER_STAGE_COMPUTE_BIT},
        {1, VK_DESCRIPTOR_TYPE_STORAGE_IMAGE, 1, VK_SHADER_STAGE_COMPUTE_BIT}};
    VkDescriptorSetLayoutCreateInfo sl{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO, nullptr, 0, 2, bindings};
    VkPushConstantRange push{VK_SHADER_STAGE_COMPUTE_BIT, 0, sizeof(PushConstants)};
    VkPipelineLayoutCreateInfo pl{VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO, nullptr, 0, 1, &g_SetLayout, 1, &push};
    VkShaderModuleCreateInfo sm{VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO, nullptr, 0, sizeof(raytest_spv), reinterpret_cast<const uint32_t*>(raytest_spv)};
    VkShaderModule module;
    if (vkCreateDescriptorSetLayout(g_Device, &sl, nullptr, &g_SetLayout) != VK_SUCCESS ||
        vkCreatePipelineLayout(g_Device, &pl, nullptr, &g_PipelineLayout) != VK_SUCCESS ||
        vkCreateShaderModule(g_Device, &sm, nullptr, &module) != VK_SUCCESS)
    { Log(true, "Pipeline objects failed"); return false; }
    VkComputePipelineCreateInfo cp{VK_STRUCTURE_TYPE_COMPUTE_PIPELINE_CREATE_INFO};
    cp.stage = {VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, nullptr, 0, VK_SHADER_STAGE_COMPUTE_BIT, module, "main"};
    cp.layout = g_PipelineLayout;
    VkResult r = vkCreateComputePipelines(g_Device, VK_NULL_HANDLE, 1, &cp, nullptr, &g_Pipeline);
    if (r != VK_SUCCESS) { Log(true, "vkCreateComputePipelines -> %d", r); return false; }

    VkDescriptorPoolSize sizes[3] = {{VK_DESCRIPTOR_TYPE_ACCELERATION_STRUCTURE_KHR, kSlots * 2}, {VK_DESCRIPTOR_TYPE_STORAGE_IMAGE, kSlots},
        {VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC, kSlots}};
    VkDescriptorPoolCreateInfo dp{VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO, nullptr, 0, kSlots * 2, 3, sizes};
    VkDescriptorPool pool;
    vkCreateDescriptorPool(g_Device, &dp, nullptr, &pool);
    // Per frame: the TLAS and the dispatch size (a dynamic uniform buffer into a ring, so each swapped dispatch gets its own).
    VkDescriptorSetLayoutBinding extraBindings[2] = {
        {0, VK_DESCRIPTOR_TYPE_ACCELERATION_STRUCTURE_KHR, 1, VK_SHADER_STAGE_COMPUTE_BIT},
        {1, VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC, 1, VK_SHADER_STAGE_COMPUTE_BIT}};
    VkDescriptorSetLayoutCreateInfo el{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO, nullptr, 0, 2, extraBindings};
    vkCreateDescriptorSetLayout(g_Device, &el, nullptr, &g_ExtraLayout);
    if (!MakeBuffer(kSizeRing * kSizeStride, VK_BUFFER_USAGE_UNIFORM_BUFFER_BIT, true, g_SizeRing)) { Log(true, "Size ring allocation failed"); return false; }

    // The resource table: textures and raw buffers by slot, written as IllusionRP registers them.
    VkDescriptorSetLayoutBinding tableBindings[2] = {
        {0, VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE, kTableSize, VK_SHADER_STAGE_COMPUTE_BIT},
        {1, VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, kTableSize, VK_SHADER_STAGE_COMPUTE_BIT}};
    VkDescriptorBindingFlags tableFlags[2] = {
        VK_DESCRIPTOR_BINDING_PARTIALLY_BOUND_BIT | VK_DESCRIPTOR_BINDING_UPDATE_AFTER_BIND_BIT | VK_DESCRIPTOR_BINDING_UPDATE_UNUSED_WHILE_PENDING_BIT,
        VK_DESCRIPTOR_BINDING_PARTIALLY_BOUND_BIT | VK_DESCRIPTOR_BINDING_UPDATE_AFTER_BIND_BIT | VK_DESCRIPTOR_BINDING_UPDATE_UNUSED_WHILE_PENDING_BIT};
    VkDescriptorSetLayoutBindingFlagsCreateInfo tf{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_BINDING_FLAGS_CREATE_INFO, nullptr, 2, tableFlags};
    VkDescriptorSetLayoutCreateInfo tl{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO, &tf, VK_DESCRIPTOR_SET_LAYOUT_CREATE_UPDATE_AFTER_BIND_POOL_BIT, 2, tableBindings};
    if (vkCreateDescriptorSetLayout(g_Device, &tl, nullptr, &g_TableLayout) != VK_SUCCESS) { Log(true, "Table layout failed"); return false; }
    VkDescriptorPoolSize tableSizes[2] = {{VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE, kTableSize}, {VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, kTableSize}};
    VkDescriptorPoolCreateInfo tp{VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO, nullptr, VK_DESCRIPTOR_POOL_CREATE_UPDATE_AFTER_BIND_BIT, 1, 2, tableSizes};
    VkDescriptorPool tablePool;
    VkDescriptorSetAllocateInfo ta{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO, nullptr, VK_NULL_HANDLE, 1, &g_TableLayout};
    if (vkCreateDescriptorPool(g_Device, &tp, nullptr, &tablePool) != VK_SUCCESS || (ta.descriptorPool = tablePool, vkAllocateDescriptorSets(g_Device, &ta, &g_TableSet)) != VK_SUCCESS)
    { Log(true, "Table set allocation failed"); return false; }

    VkAccelerationStructureGeometryKHR geometry{VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_GEOMETRY_KHR};
    geometry.geometryType = VK_GEOMETRY_TYPE_INSTANCES_KHR;
    geometry.geometry.instances = {VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_GEOMETRY_INSTANCES_DATA_KHR};
    VkAccelerationStructureBuildGeometryInfoKHR build{VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_BUILD_GEOMETRY_INFO_KHR};
    build.type = VK_ACCELERATION_STRUCTURE_TYPE_TOP_LEVEL_KHR;
    build.flags = VK_BUILD_ACCELERATION_STRUCTURE_PREFER_FAST_TRACE_BIT_KHR;
    build.geometryCount = 1;
    build.pGeometries = &geometry;
    VkAccelerationStructureBuildSizesInfoKHR size{VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_BUILD_SIZES_INFO_KHR};
    uint32_t max = kMaxInstances;
    vkGetAccelerationStructureBuildSizesKHR(g_Device, VK_ACCELERATION_STRUCTURE_BUILD_TYPE_DEVICE_KHR, &build, &max, &size);
    for (uint32_t i = 0; i < kSlots; i++)
    {
        Slot& s = g_Slots[i];
        VkDescriptorSetAllocateInfo ai{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO, nullptr, pool, 1, &g_SetLayout};
        VkDescriptorSetAllocateInfo ei{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO, nullptr, pool, 1, &g_ExtraLayout};
        if (vkAllocateDescriptorSets(g_Device, &ai, &s.set) != VK_SUCCESS || vkAllocateDescriptorSets(g_Device, &ei, &g_ExtraSets[i]) != VK_SUCCESS ||
            !MakeAccel(size.accelerationStructureSize, VK_ACCELERATION_STRUCTURE_TYPE_TOP_LEVEL_KHR, s.tlas) ||
            !MakeBuffer(size.buildScratchSize + g_ScratchAlignment, VK_BUFFER_USAGE_STORAGE_BUFFER_BIT, false, s.scratch) ||
            !MakeBuffer(sizeof(VkAccelerationStructureInstanceKHR) * kMaxInstances,
                VK_BUFFER_USAGE_ACCELERATION_STRUCTURE_BUILD_INPUT_READ_ONLY_BIT_KHR, true, s.instances))
        { Log(true, "TLAS slot allocation failed"); return false; }
        VkDescriptorBufferInfo ring{g_SizeRing.buffer, 0, 16};
        VkWriteDescriptorSet w{VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, nullptr, g_ExtraSets[i], 1, 0, 1, VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC, nullptr, &ring};
        vkUpdateDescriptorSets(g_Device, 1, &w, 0, nullptr);
    }
    g_Status |= S_PipelineReady;
    Log(false, "Ray query pipeline ready (TLAS %llu bytes for %u instances, scratch %llu, table %u)", (unsigned long long)size.accelerationStructureSize,
        kMaxInstances, (unsigned long long)size.buildScratchSize, kTableSize);
    return true;
}

void Barrier(VkCommandBuffer cmd, VkPipelineStageFlags src, VkAccessFlags srcAccess, VkPipelineStageFlags dst, VkAccessFlags dstAccess)
{
    VkMemoryBarrier b{VK_STRUCTURE_TYPE_MEMORY_BARRIER, nullptr, srcAccess, dstAccess};
    vkCmdPipelineBarrier(cmd, src, dst, 0, 1, &b, 0, nullptr, 0, nullptr);
}

uint64_t Mix(uint64_t h, uint64_t v) { return (h ^ v) * 0x100000001b3ull; }

uint64_t MeshKey(const SceneDesc& scene, const MeshDesc& m)
{
    uint64_t h = 0xcbf29ce484222325ull;
    h = Mix(h, (uint64_t)m.vertexBuffer);
    h = Mix(h, (uint64_t)m.indexBuffer);
    h = Mix(h, ((uint64_t)m.vertexCount << 32) | m.stride);
    h = Mix(h, ((uint64_t)m.positionOffset << 32) | m.index32);
    for (uint32_t g = 0; g < m.geometryCount; g++)
    {
        const GeometryDesc& gd = scene.geometries[m.firstGeometry + g];
        h = Mix(h, ((uint64_t)gd.indexStart << 32) | gd.indexCount);
        h = Mix(h, ((uint64_t)gd.baseVertex << 32) | gd.opaque);
    }
    return h;
}

struct PendingBlas
{
    const MeshDesc* mesh;
    uint64_t key;
    UnityVulkanBuffer vertices, indices;
};
struct PendingTable
{
    TableWrite write;
    UnityVulkanImage image;
    UnityVulkanBuffer buffer;
};

int g_BuildLogs;

// Builds new BLASes and this frame's TLAS from the latest scene, and applies resource table writes. With a trace description,
// also runs the spike's own ray query shader into its target.
void BuildScene(const TraceDesc* d)
{
    if (!g_Rt || !(g_Status & S_DeviceReady)) { Log(true, "Build called without a ray tracing device (status 0x%x)", g_Status); return; }
    if (!EnsurePipeline()) return;
    SceneDesc scene;
    std::vector<TableWrite> writes;
    {
        std::lock_guard lock(g_SceneLock);
        scene = g_Scene;
        writes.swap(g_TableWrites);
    }

    // Unity resource access first: each Access call invalidates the recording state.
    std::vector<uint64_t> keys(scene.meshes.size());
    std::vector<PendingBlas> pending;
    for (size_t i = 0; i < scene.meshes.size(); i++)
    {
        const MeshDesc& m = scene.meshes[i];
        keys[i] = MeshKey(scene, m);
        if (g_Blas.count(keys[i])) continue;
        bool queued = false;
        for (auto& p : pending) queued = queued || p.key == keys[i];
        if (queued) continue;
        PendingBlas p{&m, keys[i]};
        if (!g_Vk->AccessBuffer(m.vertexBuffer, VK_PIPELINE_STAGE_ACCELERATION_STRUCTURE_BUILD_BIT_KHR, VK_ACCESS_SHADER_READ_BIT,
                kUnityVulkanResourceAccess_PipelineBarrier, &p.vertices) ||
            !g_Vk->AccessBuffer(m.indexBuffer, VK_PIPELINE_STAGE_ACCELERATION_STRUCTURE_BUILD_BIT_KHR, VK_ACCESS_SHADER_READ_BIT,
                kUnityVulkanResourceAccess_PipelineBarrier, &p.indices))
        { Log(true, "AccessBuffer failed for mesh %zu", i); continue; }
        pending.push_back(p);
    }
    std::vector<PendingTable> table;
    for (const TableWrite& w : writes)
    {
        PendingTable t{w};
        if (w.kind == 0 && !g_Vk->AccessTexture(w.resource, UnityVulkanWholeImage, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, VK_ACCESS_SHADER_READ_BIT, kUnityVulkanResourceAccess_PipelineBarrier, &t.image))
        { Log(true, "Table slot %d: AccessTexture failed", w.slot); continue; }
        if (w.kind == 1 && !g_Vk->AccessBuffer(w.resource, VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, VK_ACCESS_SHADER_READ_BIT,
                kUnityVulkanResourceAccess_PipelineBarrier, &t.buffer))
        { Log(true, "Table slot %d: AccessBuffer failed", w.slot); continue; }
        table.push_back(t);
    }
    UnityVulkanImage image{};
    if (d)
    {
        bool accessed = d->targetRenderBuffer
            ? g_Vk->AccessRenderBufferTexture((UnityRenderBuffer)d->targetRenderBuffer, UnityVulkanWholeImage, VK_IMAGE_LAYOUT_GENERAL,
                  VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, VK_ACCESS_SHADER_WRITE_BIT, kUnityVulkanResourceAccess_PipelineBarrier, &image)
            : false;
        if (!accessed)
            accessed = g_Vk->AccessTexture(d->targetTexture, UnityVulkanWholeImage, VK_IMAGE_LAYOUT_GENERAL, VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT,
                VK_ACCESS_SHADER_WRITE_BIT, kUnityVulkanResourceAccess_PipelineBarrier, &image);
        if (!accessed || image.image == VK_NULL_HANDLE) { Log(true, "Could not access the target texture"); return; }
        if (image.format != VK_FORMAT_R16G16B16A16_SFLOAT || !(image.usage & VK_IMAGE_USAGE_STORAGE_BIT))
        { Log(true, "Target must be ARGBHalf with random write (format %d, usage 0x%x)", image.format, image.usage); return; }
    }

    // Resource table descriptors. A cleared slot keeps its old descriptor: the table is partially bound and IllusionRP stops using it.
    for (const PendingTable& t : table)
    {
        if (t.write.kind == 2) continue;
        VkWriteDescriptorSet w{VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, nullptr, g_TableSet, (uint32_t)t.write.kind, (uint32_t)t.write.slot, 1};
        VkDescriptorImageInfo imageInfo{};
        VkDescriptorBufferInfo bufferInfo{};
        if (t.write.kind == 0)
        {
            uint64_t viewKey = Mix((uint64_t)t.image.image, t.image.format);
            VkImageView& view = g_Views[viewKey];
            if (!view)
            {
                VkImageViewCreateInfo vi{VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO};
                vi.image = t.image.image;
                vi.viewType = VK_IMAGE_VIEW_TYPE_2D;
                vi.format = t.image.format;
                vi.subresourceRange = {VK_IMAGE_ASPECT_COLOR_BIT, 0, VK_REMAINING_MIP_LEVELS, 0, 1};
                if (vkCreateImageView(g_Device, &vi, nullptr, &view) != VK_SUCCESS) { Log(true, "Table slot %d: view failed", t.write.slot); continue; }
            }
            imageInfo = {VK_NULL_HANDLE, view, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL};
            w.descriptorType = VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE;
            w.pImageInfo = &imageInfo;
        }
        else
        {
            bufferInfo = {t.buffer.buffer, 0, VK_WHOLE_SIZE};
            w.descriptorType = VK_DESCRIPTOR_TYPE_STORAGE_BUFFER;
            w.pBufferInfo = &bufferInfo;
        }
        vkUpdateDescriptorSets(g_Device, 1, &w, 0, nullptr);
    }

    UnityVulkanRecordingState rs;
    if (!g_Vk->CommandRecordingState(&rs, kUnityVulkanGraphicsQueueAccess_DontCare) || !rs.commandBuffer)
    { Log(true, "No Unity command buffer"); return; }
    VkCommandBuffer cmd = rs.commandBuffer;
    if (g_BuildLogs++ < 3)
        Log(false, "Build: %zu meshes (%zu new), %zu instances, %zu table writes", scene.meshes.size(), pending.size(), scene.instances.size(), table.size());

    for (const PendingBlas& p : pending)
    {
        const MeshDesc& m = *p.mesh;
        std::vector<VkAccelerationStructureGeometryKHR> geometries;
        std::vector<VkAccelerationStructureBuildRangeInfoKHR> ranges;
        std::vector<uint32_t> counts;
        VkDeviceAddress vertices = AddressOf(p.vertices.buffer) + m.positionOffset, indices = AddressOf(p.indices.buffer);
        uint32_t indexSize = m.index32 ? 4 : 2, total = 0;
        for (uint32_t g = 0; g < m.geometryCount; g++)
        {
            const GeometryDesc& gd = scene.geometries[m.firstGeometry + g];
            VkAccelerationStructureGeometryKHR geo{VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_GEOMETRY_KHR};
            geo.geometryType = VK_GEOMETRY_TYPE_TRIANGLES_KHR;
            geo.flags = gd.opaque ? VK_GEOMETRY_OPAQUE_BIT_KHR : VK_GEOMETRY_NO_DUPLICATE_ANY_HIT_INVOCATION_BIT_KHR;
            auto& t = geo.geometry.triangles;
            t.sType = VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_GEOMETRY_TRIANGLES_DATA_KHR;
            t.vertexFormat = VK_FORMAT_R32G32B32_SFLOAT;
            t.vertexData.deviceAddress = vertices;
            t.vertexStride = m.stride;
            t.maxVertex = m.vertexCount - 1;
            t.indexType = m.index32 ? VK_INDEX_TYPE_UINT32 : VK_INDEX_TYPE_UINT16;
            t.indexData.deviceAddress = indices;
            geometries.push_back(geo);
            ranges.push_back({gd.indexCount / 3, gd.indexStart * indexSize, gd.baseVertex, 0});
            counts.push_back(gd.indexCount / 3);
            total += gd.indexCount / 3;
        }
        VkAccelerationStructureBuildGeometryInfoKHR b{VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_BUILD_GEOMETRY_INFO_KHR};
        b.type = VK_ACCELERATION_STRUCTURE_TYPE_BOTTOM_LEVEL_KHR;
        b.flags = VK_BUILD_ACCELERATION_STRUCTURE_PREFER_FAST_TRACE_BIT_KHR;
        b.geometryCount = (uint32_t)geometries.size();
        b.pGeometries = geometries.data();
        VkAccelerationStructureBuildSizesInfoKHR size{VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_BUILD_SIZES_INFO_KHR};
        vkGetAccelerationStructureBuildSizesKHR(g_Device, VK_ACCELERATION_STRUCTURE_BUILD_TYPE_DEVICE_KHR, &b, counts.data(), &size);
        Accel blas;
        Buffer scratch;
        if (!MakeAccel(size.accelerationStructureSize, VK_ACCELERATION_STRUCTURE_TYPE_BOTTOM_LEVEL_KHR, blas) ||
            !MakeBuffer(size.buildScratchSize + g_ScratchAlignment, VK_BUFFER_USAGE_STORAGE_BUFFER_BIT, false, scratch))
        { Log(true, "BLAS allocation failed"); return; }
        g_Garbage.push_back(scratch);
        b.dstAccelerationStructure = blas.handle;
        b.scratchData.deviceAddress = AlignUp(scratch.address, g_ScratchAlignment);
        const VkAccelerationStructureBuildRangeInfoKHR* rangePointer = ranges.data();
        vkCmdBuildAccelerationStructuresKHR(cmd, 1, &b, &rangePointer);
        g_Blas[p.key] = blas;
        Log(false, "Built BLAS: %u geometries, %u triangles (%llu bytes)", m.geometryCount, total, (unsigned long long)size.accelerationStructureSize);
    }
    if (!pending.empty())
        Barrier(cmd, VK_PIPELINE_STAGE_ACCELERATION_STRUCTURE_BUILD_BIT_KHR, VK_ACCESS_ACCELERATION_STRUCTURE_WRITE_BIT_KHR,
            VK_PIPELINE_STAGE_ACCELERATION_STRUCTURE_BUILD_BIT_KHR, VK_ACCESS_ACCELERATION_STRUCTURE_READ_BIT_KHR);

    uint32_t slotIndex = g_Frame++ % kSlots;
    Slot& slot = g_Slots[slotIndex];
    auto* instances = static_cast<VkAccelerationStructureInstanceKHR*>(slot.instances.mapped);
    uint32_t count = 0;
    for (const InstanceDesc& src : scene.instances)
    {
        if (count == kMaxInstances || src.mesh >= scene.meshes.size()) continue;
        auto blas = g_Blas.find(keys[src.mesh]);
        if (blas == g_Blas.end()) continue;
        VkAccelerationStructureInstanceKHR& dst = instances[count++];
        memcpy(dst.transform.matrix, src.transform, sizeof(dst.transform.matrix));
        dst.instanceCustomIndex = src.customIndex;
        dst.mask = src.mask ? src.mask : 0xFF;
        dst.instanceShaderBindingTableRecordOffset = 0;
        dst.flags = VK_GEOMETRY_INSTANCE_TRIANGLE_FACING_CULL_DISABLE_BIT_KHR | src.flags;
        dst.accelerationStructureReference = blas->second.address;
    }
    VkAccelerationStructureGeometryKHR tg{VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_GEOMETRY_KHR};
    tg.geometryType = VK_GEOMETRY_TYPE_INSTANCES_KHR;
    tg.geometry.instances = {VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_GEOMETRY_INSTANCES_DATA_KHR};
    tg.geometry.instances.data.deviceAddress = slot.instances.address;
    VkAccelerationStructureBuildGeometryInfoKHR tb{VK_STRUCTURE_TYPE_ACCELERATION_STRUCTURE_BUILD_GEOMETRY_INFO_KHR};
    tb.type = VK_ACCELERATION_STRUCTURE_TYPE_TOP_LEVEL_KHR;
    tb.flags = VK_BUILD_ACCELERATION_STRUCTURE_PREFER_FAST_TRACE_BIT_KHR;
    tb.mode = VK_BUILD_ACCELERATION_STRUCTURE_MODE_BUILD_KHR;
    tb.geometryCount = 1;
    tb.pGeometries = &tg;
    tb.dstAccelerationStructure = slot.tlas.handle;
    tb.scratchData.deviceAddress = AlignUp(slot.scratch.address, g_ScratchAlignment);
    VkAccelerationStructureBuildRangeInfoKHR tr{count, 0, 0, 0};
    const VkAccelerationStructureBuildRangeInfoKHR* tranges = &tr;
    vkCmdBuildAccelerationStructuresKHR(cmd, 1, &tb, &tranges);
    Barrier(cmd, VK_PIPELINE_STAGE_ACCELERATION_STRUCTURE_BUILD_BIT_KHR, VK_ACCESS_ACCELERATION_STRUCTURE_WRITE_BIT_KHR,
        VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, VK_ACCESS_ACCELERATION_STRUCTURE_READ_BIT_KHR);

    VkWriteDescriptorSetAccelerationStructureKHR extraWrite{VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET_ACCELERATION_STRUCTURE_KHR, nullptr, 1, &slot.tlas.handle};
    VkWriteDescriptorSet extra{VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, &extraWrite, g_ExtraSets[slotIndex], 0, 0, 1, VK_DESCRIPTOR_TYPE_ACCELERATION_STRUCTURE_KHR};
    vkUpdateDescriptorSets(g_Device, 1, &extra, 0, nullptr);
    g_CurrentExtra = g_ExtraSets[slotIndex];
    if (!d) return;

    VkImageView& view = g_Views[Mix((uint64_t)image.image, image.format)];
    if (!view)
    {
        VkImageViewCreateInfo vi{VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO};
        vi.image = image.image;
        vi.viewType = VK_IMAGE_VIEW_TYPE_2D;
        vi.format = image.format;
        vi.subresourceRange = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1};
        if (vkCreateImageView(g_Device, &vi, nullptr, &view) != VK_SUCCESS) { Log(true, "vkCreateImageView failed"); return; }
    }
    VkWriteDescriptorSetAccelerationStructureKHR asWrite{VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET_ACCELERATION_STRUCTURE_KHR, nullptr, 1, &slot.tlas.handle};
    VkDescriptorImageInfo imageInfo{VK_NULL_HANDLE, view, VK_IMAGE_LAYOUT_GENERAL};
    VkWriteDescriptorSet traceWrites[2] = {
        {VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, &asWrite, slot.set, 0, 0, 1, VK_DESCRIPTOR_TYPE_ACCELERATION_STRUCTURE_KHR},
        {VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, nullptr, slot.set, 1, 0, 1, VK_DESCRIPTOR_TYPE_STORAGE_IMAGE, &imageInfo}};
    vkUpdateDescriptorSets(g_Device, 2, traceWrites, 0, nullptr);

    PushConstants pc;
    memcpy(pc.camPos, d->camPos, sizeof(float) * 20);
    pc.width = d->width;
    pc.height = d->height;
    vkCmdBindPipeline(cmd, VK_PIPELINE_BIND_POINT_COMPUTE, g_Pipeline);
    vkCmdBindDescriptorSets(cmd, VK_PIPELINE_BIND_POINT_COMPUTE, g_PipelineLayout, 0, 1, &slot.set, 0, nullptr);
    vkCmdPushConstants(cmd, g_PipelineLayout, VK_SHADER_STAGE_COMPUTE_BIT, 0, sizeof pc, &pc);
    vkCmdDispatch(cmd, (d->width + 7) / 8, (d->height + 7) / 8, 1);
    Barrier(cmd, VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, VK_ACCESS_SHADER_WRITE_BIT, VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT | VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT,
        VK_ACCESS_SHADER_READ_BIT);

    if (!(g_Status & S_Traced)) Log(false, "First trace: %u instances, %ux%u", count, d->width, d->height);
    g_Status |= S_Traced;
    g_TraceCount++;
}

void UNITY_INTERFACE_API OnTrace(int, void* data) { BuildScene(static_cast<const TraceDesc*>(data)); }
void UNITY_INTERFACE_API OnBuild(int, void*) { BuildScene(nullptr); }

// ---------------------------------------------------------------- carrier swap
// Unity compiles and binds a carrier compute shader that declares the real program's resources, minus the TLAS. The next dispatch
// with that carrier bound after an arm runs the real program instead. Its pipeline layout is the carrier's set layouts plus one set
// for the TLAS; layouts are compatible per set, so the sets Unity bound stay valid through the swap and nothing has to be rebound.

using Spirv = std::vector<uint32_t>;
struct ComputeInfo
{
    std::shared_ptr<const Spirv> spirv;
    std::string entry;
    VkPipelineLayout layout = VK_NULL_HANDLE;
};
struct LayoutInfo
{
    std::vector<VkDescriptorSetLayout> sets;
    std::vector<VkPushConstantRange> push;
};
struct Swap
{
    VkPipeline pipeline = VK_NULL_HANDLE;
    VkPipelineLayout layout = VK_NULL_HANDLE;
    uint32_t extraSet = 0; // TLAS and dispatch size; the resource table is the set after it
    bool failed = false;
};
struct Program
{
    Spirv spirv;
    std::string entry, error;
    std::unordered_map<VkPipeline, Swap> swaps;    // keyed by Unity's carrier pipeline
    std::unordered_map<VkPipeline, bool> carriers; // whether a pipeline declares every binding the program needs
    uint64_t dispatches = 0;
};

std::mutex g_Track;
std::unordered_map<VkShaderModule, std::shared_ptr<const Spirv>> g_ComputeModules;
std::unordered_map<VkPipeline, ComputeInfo> g_Computes;
std::unordered_map<VkPipelineLayout, LayoutInfo> g_Layouts;
std::unordered_map<VkDescriptorSetLayout, std::vector<VkDescriptorSetLayoutBinding>> g_SetLayouts;
// Unity's plugin events and its dispatches don't always land on the same command buffer, so arming sets a pending program that the
// next dispatch with a matching carrier bound takes. A CommandBuffer runs in order on the render thread, so that is the carrier's.
std::shared_ptr<Program> g_Pending;
uint32_t g_PendingWidth, g_PendingHeight;
std::unordered_map<VkCommandBuffer, VkPipeline> g_Bound;
std::atomic<int> g_ArmedCount;
std::atomic<uint64_t> g_Counters[6]; // arms, dispatch hook calls, dispatches while armed, carrier matches, compute binds, compute pipelines created
std::atomic<int> g_MismatchLogs;
std::unordered_map<uintptr_t, std::shared_ptr<Program>> g_Programs;
uintptr_t g_NextProgram = 1;

PFN_vkCreateShaderModule realCreateShaderModule;
PFN_vkCreateComputePipelines realCreateComputePipelines;
PFN_vkCreatePipelineLayout realCreatePipelineLayout;
PFN_vkCreateDescriptorSetLayout realCreateDescriptorSetLayout;
PFN_vkCmdBindPipeline realCmdBindPipeline;
PFN_vkCmdDispatch realCmdDispatch;

template<class F> F Real(F& f, VkDevice d, const char* name)
{
    if (!f) f = (F)RealDeviceFunction(d, name);
    return f;
}

void Fail(Program& program, const char* fmt, ...)
{
    char buf[2048];
    va_list a;
    va_start(a, fmt);
    vsnprintf(buf, sizeof buf, fmt, a);
    va_end(a);
    {
        std::lock_guard lock(g_Track);
        program.error = buf;
    }
    Log(true, "%s", buf);
}

bool IsCompute(const uint32_t* code, size_t words)
{
    for (size_t i = 5; i < words;)
    {
        uint32_t op = code[i] & 0xFFFF, n = code[i] >> 16;
        if (!n) break;
        if (op == 15 && code[i + 1] == 5) return true; // OpEntryPoint GLCompute
        i += n;
    }
    return false;
}

struct SpirvResource
{
    std::string name;
    uint32_t set = ~0u, binding = ~0u;
    size_t setWord = 0, bindingWord = 0;
    bool accel = false;
};

std::unordered_map<uint32_t, SpirvResource> Reflect(const Spirv& s)
{
    std::unordered_map<uint32_t, std::string> names;
    std::unordered_map<uint32_t, uint32_t> pointee, element, variableType;
    std::unordered_set<uint32_t> accelTypes;
    std::unordered_map<uint32_t, SpirvResource> resources;
    for (size_t i = 5; i < s.size();)
    {
        uint32_t op = s[i] & 0xFFFF, n = s[i] >> 16;
        if (!n) break;
        switch (op)
        {
        case 5: names[s[i + 1]] = reinterpret_cast<const char*>(&s[i + 2]); break; // OpName
        case 71:                                                                   // OpDecorate
            if (s[i + 2] == 34) { resources[s[i + 1]].set = s[i + 3]; resources[s[i + 1]].setWord = i + 3; }
            if (s[i + 2] == 33) { resources[s[i + 1]].binding = s[i + 3]; resources[s[i + 1]].bindingWord = i + 3; }
            break;
        case 5341: accelTypes.insert(s[i + 1]); break;        // OpTypeAccelerationStructureKHR
        case 32: pointee[s[i + 1]] = s[i + 3]; break;          // OpTypePointer
        case 28: case 29: element[s[i + 1]] = s[i + 2]; break; // OpTypeArray, OpTypeRuntimeArray
        case 59: variableType[s[i + 2]] = s[i + 1]; break;     // OpVariable
        }
        i += n;
    }
    for (auto it = resources.begin(); it != resources.end();)
    {
        SpirvResource& r = it->second;
        if (r.set == ~0u || r.binding == ~0u) { it = resources.erase(it); continue; }
        r.name = names[it->first];
        uint32_t type = pointee[variableType[it->first]];
        while (element.count(type)) type = element[type];
        r.accel = accelTypes.count(type) > 0;
        ++it;
    }
    return resources;
}

std::string Describe(const std::unordered_map<uint32_t, SpirvResource>& resources)
{
    std::vector<const SpirvResource*> sorted;
    for (auto& [id, r] : resources) sorted.push_back(&r);
    std::sort(sorted.begin(), sorted.end(), [](auto* a, auto* b) { return a->set != b->set ? a->set < b->set : a->binding < b->binding; });
    std::string out;
    for (auto* r : sorted)
        out += "  (" + std::to_string(r->set) + "," + std::to_string(r->binding) + ") " + (r->name.empty() ? "<unnamed>" : r->name) +
            (r->accel ? " [accel]" : "") + "\n";
    return out;
}

// Bound by the plugin rather than Unity: (set offset from the extra set, binding).
bool PluginBinding(const SpirvResource& r, uint32_t& setOffset, uint32_t& binding)
{
    if (r.accel) { setOffset = 0; binding = 0; return true; }
    if (r.name == "PathTracingInlineDispatch") { setOffset = 0; binding = 1; return true; }
    if (r.name == "_PathTracingInlineTextures") { setOffset = 1; binding = 0; return true; }
    if (r.name == "_PathTracingInlineBuffers") { setOffset = 1; binding = 1; return true; }
    return false;
}

// Uniform block member offsets by block and member name, to check the carrier's cbuffer layouts against the real program's.
std::unordered_map<std::string, std::unordered_map<std::string, uint32_t>> BlockLayouts(const Spirv& s)
{
    std::unordered_map<uint32_t, std::string> names;
    std::unordered_map<uint64_t, std::string> memberNames;
    std::unordered_map<uint64_t, uint32_t> offsets;
    std::unordered_map<uint32_t, uint32_t> pointee;
    std::vector<std::pair<uint32_t, uint32_t>> uniforms; // variable, pointer type
    for (size_t i = 5; i < s.size();)
    {
        uint32_t op = s[i] & 0xFFFF, n = s[i] >> 16;
        if (!n) break;
        if (op == 5) names[s[i + 1]] = reinterpret_cast<const char*>(&s[i + 2]);
        else if (op == 6) memberNames[((uint64_t)s[i + 1] << 32) | s[i + 2]] = reinterpret_cast<const char*>(&s[i + 3]);
        else if (op == 72 && s[i + 3] == 35) offsets[((uint64_t)s[i + 1] << 32) | s[i + 2]] = s[i + 4];
        else if (op == 32) pointee[s[i + 1]] = s[i + 3];
        else if (op == 59 && s[i + 3] == 2) uniforms.push_back({s[i + 2], s[i + 1]}); // StorageClass Uniform
        i += n;
    }
    std::unordered_map<std::string, std::unordered_map<std::string, uint32_t>> result;
    for (auto [variable, pointer] : uniforms)
    {
        uint32_t type = pointee[pointer];
        auto& block = result[names[variable]];
        for (auto& [key, name] : memberNames)
            if ((key >> 32) == type && offsets.count(key)) block[name] = offsets[key];
    }
    return result;
}

void CheckLayouts(const Spirv& real, const Spirv& carrier)
{
    auto a = BlockLayouts(real), b = BlockLayouts(carrier);
    int mismatches = 0;
    for (auto& [block, members] : a)
    {
        auto other = b.find(block);
        if (other == b.end()) continue;
        for (auto& [member, offset] : members)
        {
            auto found = other->second.find(member);
            if (found != other->second.end() && found->second != offset && mismatches++ < 20)
                Log(true, "cbuffer %s.%s: real program offset %u, carrier offset %u", block.c_str(), member.c_str(), offset, found->second);
        }
    }
    Log(false, "Checked %zu cbuffer layouts against the carrier: %d mismatches", a.size(), mismatches);
}

// Rewrites the real program's set/binding decorations to the carrier's, by name. Plugin-bound resources go to the plugin's sets.
bool Remap(Spirv& real, const Spirv& carrier, uint32_t extraSet, std::string& error)
{
    auto carrierResources = Reflect(carrier);
    std::unordered_map<std::string, const SpirvResource*> byName;
    for (auto& [id, r] : carrierResources)
        if (!r.name.empty()) byName[r.name] = &r;
    auto realResources = Reflect(real);
    Log(false, "Carrier bindings:\n%sReal program bindings:\n%s", Describe(carrierResources).c_str(), Describe(realResources).c_str());
    for (auto& [id, r] : realResources)
    {
        uint32_t setOffset, binding;
        if (PluginBinding(r, setOffset, binding))
        {
            real[r.setWord] = extraSet + setOffset;
            real[r.bindingWord] = binding;
            continue;
        }
        auto found = byName.find(r.name);
        if (found == byName.end()) { error = "carrier has no binding named '" + r.name + "'"; return false; }
        real[r.setWord] = found->second->set;
        real[r.bindingWord] = found->second->binding;
    }
    return true;
}

void Dump(const char* path, const Spirv& code)
{
    if (FILE* f = fopen(path, "wb")) { fwrite(code.data(), 4, code.size(), f); fclose(f); }
}

const char* DescriptorName(VkDescriptorType t)
{
    switch (t)
    {
    case VK_DESCRIPTOR_TYPE_SAMPLER: return "sampler";
    case VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER: return "combined";
    case VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE: return "sampled-image";
    case VK_DESCRIPTOR_TYPE_STORAGE_IMAGE: return "storage-image";
    case VK_DESCRIPTOR_TYPE_UNIFORM_TEXEL_BUFFER: return "uniform-texel";
    case VK_DESCRIPTOR_TYPE_STORAGE_TEXEL_BUFFER: return "storage-texel";
    case VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER: return "ubo";
    case VK_DESCRIPTOR_TYPE_STORAGE_BUFFER: return "ssbo";
    case VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC: return "ubo-dynamic";
    case VK_DESCRIPTOR_TYPE_STORAGE_BUFFER_DYNAMIC: return "ssbo-dynamic";
    default: return "other";
    }
}

bool BuildSwap(Program& program, VkPipeline carrier, Swap& swap)
{
    ComputeInfo info;
    LayoutInfo layout;
    std::string sets;
    {
        std::lock_guard lock(g_Track);
        auto c = g_Computes.find(carrier);
        if (c != g_Computes.end()) info = c->second;
        auto l = g_Layouts.find(info.layout);
        if (l != g_Layouts.end()) layout = l->second;
        for (size_t i = 0; i < layout.sets.size(); i++)
        {
            sets += "  set " + std::to_string(i) + ":";
            for (auto& b : g_SetLayouts[layout.sets[i]])
                sets += " " + std::to_string(b.binding) + "=" + DescriptorName(b.descriptorType) + (b.descriptorCount != 1 ? "[" + std::to_string(b.descriptorCount) + "]" : "");
            sets += "\n";
        }
    }
    if (!info.spirv) { Fail(program, "Carrier pipeline %p has no captured SPIR-V", (void*)carrier); return false; }
    if (layout.sets.empty() && info.layout) Log(false, "Carrier layout %p has no captured set layouts", (void*)info.layout);
    Log(false, "Carrier pipeline %p: entry '%s', %zu sets, %zu push ranges\n%s", (void*)carrier, info.entry.c_str(), layout.sets.size(),
        layout.push.size(), sets.c_str());

    Spirv real = program.spirv;
    std::string error;
    swap.extraSet = (uint32_t)layout.sets.size();
    if (!Remap(real, *info.spirv, swap.extraSet, error)) { Fail(program, "Remap failed: %s", error.c_str()); return false; }
    CheckLayouts(real, *info.spirv);
    Dump("Logs/IllusionVulkanRT-carrier.spv", *info.spirv);
    Dump("Logs/IllusionVulkanRT-real.spv", real);

    std::vector<VkDescriptorSetLayout> extended = layout.sets;
    extended.push_back(g_ExtraLayout);
    extended.push_back(g_TableLayout);
    VkPipelineLayoutCreateInfo pl{VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO, nullptr, 0, (uint32_t)extended.size(), extended.data(),
        (uint32_t)layout.push.size(), layout.push.data()};
    VkShaderModuleCreateInfo sm{VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO, nullptr, 0, real.size() * 4, real.data()};
    VkShaderModule module;
    if (vkCreatePipelineLayout(g_Device, &pl, nullptr, &swap.layout) != VK_SUCCESS ||
        vkCreateShaderModule(g_Device, &sm, nullptr, &module) != VK_SUCCESS)
    { Fail(program, "Swap layout or module creation failed"); return false; }
    VkComputePipelineCreateInfo cp{VK_STRUCTURE_TYPE_COMPUTE_PIPELINE_CREATE_INFO};
    cp.stage = {VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, nullptr, 0, VK_SHADER_STAGE_COMPUTE_BIT, module, program.entry.c_str()};
    cp.layout = swap.layout;
    VkResult r = vkCreateComputePipelines(g_Device, VK_NULL_HANDLE, 1, &cp, nullptr, &swap.pipeline);
    if (r != VK_SUCCESS) { Fail(program, "Swap pipeline creation failed (%d)", r); return false; }
    Log(false, "Swap pipeline ready for carrier %p (plugin sets %u and %u)", (void*)carrier, swap.extraSet, swap.extraSet + 1);
    return true;
}

bool SwapDispatch(VkCommandBuffer cmd, Program& program, VkPipeline carrier, uint32_t width, uint32_t height, uint32_t x, uint32_t y, uint32_t z)
{
    if (!g_CurrentExtra) { Fail(program, "No TLAS has been built yet"); return false; }
    Swap& swap = program.swaps[carrier];
    if (swap.failed) return false;
    if (!swap.pipeline && !BuildSwap(program, carrier, swap)) { swap.failed = true; return false; }
    vkCmdBindPipeline(cmd, VK_PIPELINE_BIND_POINT_COMPUTE, swap.pipeline);
    uint32_t ring = g_SizeIndex++ % kSizeRing;
    uint32_t* size = reinterpret_cast<uint32_t*>(static_cast<char*>(g_SizeRing.mapped) + ring * kSizeStride);
    size[0] = width ? width : x * 8;
    size[1] = height ? height : y * 8;
    size[2] = size[3] = 0;
    VkDescriptorSet sets[2] = {g_CurrentExtra, g_TableSet};
    uint32_t offset = ring * kSizeStride;
    vkCmdBindDescriptorSets(cmd, VK_PIPELINE_BIND_POINT_COMPUTE, swap.layout, swap.extraSet, 2, sets, 1, &offset);
    vkCmdDispatch(cmd, x, y, z);
    vkCmdBindPipeline(cmd, VK_PIPELINE_BIND_POINT_COMPUTE, carrier);
    std::lock_guard lock(g_Track);
    program.dispatches++;
    return true;
}

void UNITY_INTERFACE_API OnArm(int, void* data)
{
    std::shared_ptr<Program> program;
    {
        std::lock_guard lock(g_Track);
        auto it = g_Programs.find(reinterpret_cast<uintptr_t>(data) >> 48);
        if (it != g_Programs.end()) program = it->second;
    }
    if (!program) { Log(true, "Arm: unknown program %p", data); return; }
    UnityVulkanRecordingState rs{};
    g_Vk->CommandRecordingState(&rs, kUnityVulkanGraphicsQueueAccess_DontCare);
    if (g_Counters[0]++ < 3) Log(false, "Arm: program on command buffer %p (level %d, subpass %d)", (void*)rs.commandBuffer, rs.commandBufferLevel, rs.subPassIndex);
    std::lock_guard lock(g_Track);
    if (g_Pending && g_MismatchLogs++ < 5) Log(false, "Arm: previous arm was never consumed");
    g_Pending = program;
    g_PendingWidth = (uint32_t)((reinterpret_cast<uintptr_t>(data) >> 24) & 0xFFFFFF);
    g_PendingHeight = (uint32_t)(reinterpret_cast<uintptr_t>(data) & 0xFFFFFF);
    g_ArmedCount = 1;
}

VKAPI_ATTR VkResult VKAPI_CALL HookCreateShaderModule(VkDevice d, const VkShaderModuleCreateInfo* ci, const VkAllocationCallbacks* a, VkShaderModule* out)
{
    VkResult r = Real(realCreateShaderModule, d, "vkCreateShaderModule")(d, ci, a, out);
    if (r == VK_SUCCESS && IsCompute(ci->pCode, ci->codeSize / 4))
    {
        auto copy = std::make_shared<const Spirv>(ci->pCode, ci->pCode + ci->codeSize / 4);
        std::lock_guard lock(g_Track);
        g_ComputeModules[*out] = std::move(copy);
    }
    return r;
}

VKAPI_ATTR VkResult VKAPI_CALL HookCreateComputePipelines(VkDevice d, VkPipelineCache cache, uint32_t count, const VkComputePipelineCreateInfo* infos,
    const VkAllocationCallbacks* a, VkPipeline* out)
{
    VkResult r = Real(realCreateComputePipelines, d, "vkCreateComputePipelines")(d, cache, count, infos, a, out);
    g_Counters[5] += count;
    std::lock_guard lock(g_Track);
    for (uint32_t i = 0; i < count; i++)
    {
        if (!out[i]) continue;
        std::shared_ptr<const Spirv> spirv;
        auto module = g_ComputeModules.find(infos[i].stage.module);
        if (module != g_ComputeModules.end()) spirv = module->second;
        else if (auto* inlined = FindInChain<VkShaderModuleCreateInfo>(infos[i].stage.pNext, VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO))
            spirv = std::make_shared<const Spirv>(inlined->pCode, inlined->pCode + inlined->codeSize / 4);
        g_Computes[out[i]] = {spirv, infos[i].stage.pName ? infos[i].stage.pName : "", infos[i].layout};
    }
    return r;
}

VKAPI_ATTR VkResult VKAPI_CALL HookCreatePipelineLayout(VkDevice d, const VkPipelineLayoutCreateInfo* ci, const VkAllocationCallbacks* a, VkPipelineLayout* out)
{
    VkResult r = Real(realCreatePipelineLayout, d, "vkCreatePipelineLayout")(d, ci, a, out);
    if (r == VK_SUCCESS)
    {
        std::lock_guard lock(g_Track);
        g_Layouts[*out] = {{ci->pSetLayouts, ci->pSetLayouts + ci->setLayoutCount},
            {ci->pPushConstantRanges, ci->pPushConstantRanges + ci->pushConstantRangeCount}};
    }
    return r;
}

VKAPI_ATTR VkResult VKAPI_CALL HookCreateDescriptorSetLayout(VkDevice d, const VkDescriptorSetLayoutCreateInfo* ci, const VkAllocationCallbacks* a,
    VkDescriptorSetLayout* out)
{
    VkResult r = Real(realCreateDescriptorSetLayout, d, "vkCreateDescriptorSetLayout")(d, ci, a, out);
    if (r == VK_SUCCESS)
    {
        std::vector<VkDescriptorSetLayoutBinding> bindings(ci->pBindings, ci->pBindings + ci->bindingCount);
        for (auto& b : bindings) b.pImmutableSamplers = nullptr;
        std::lock_guard lock(g_Track);
        g_SetLayouts[*out] = std::move(bindings);
    }
    return r;
}

VKAPI_ATTR void VKAPI_CALL HookCmdBindPipeline(VkCommandBuffer cmd, VkPipelineBindPoint point, VkPipeline pipeline)
{
    Real(realCmdBindPipeline, g_Device, "vkCmdBindPipeline")(cmd, point, pipeline);
    if (point != VK_PIPELINE_BIND_POINT_COMPUTE) return;
    g_Counters[4]++;
    std::lock_guard lock(g_Track);
    g_Bound[cmd] = pipeline;
}

bool IsCarrier(Program& program, VkPipeline pipeline)
{
    auto known = program.carriers.find(pipeline);
    if (known != program.carriers.end()) return known->second;
    bool carrier = false;
    auto info = g_Computes.find(pipeline);
    if (info != g_Computes.end() && info->second.spirv)
    {
        std::unordered_set<std::string> names;
        for (auto& [id, r] : Reflect(*info->second.spirv)) names.insert(r.name);
        auto needed = Reflect(program.spirv);
        std::string missing;
        size_t found = 0, total = 0;
        for (auto& [id, r] : needed)
        {
            uint32_t setOffset, binding;
            if (PluginBinding(r, setOffset, binding)) continue;
            total++;
            if (names.count(r.name)) found++;
            else missing += r.name + " ";
        }
        carrier = total > 0 && found == total;
        // A near miss is almost certainly the carrier with a binding the generator left out.
        if (!carrier && found * 2 > total)
            Log(true, "Pipeline %p looks like the carrier but lacks %zu of %zu bindings: %s", (void*)pipeline, total - found, total, missing.c_str());
    }
    return program.carriers[pipeline] = carrier;
}

VKAPI_ATTR void VKAPI_CALL HookCmdDispatch(VkCommandBuffer cmd, uint32_t x, uint32_t y, uint32_t z)
{
    g_Counters[1]++;
    if (g_ArmedCount.load(std::memory_order_relaxed))
    {
        g_Counters[2]++;
        std::shared_ptr<Program> program;
        VkPipeline carrier = VK_NULL_HANDLE;
        {
            std::lock_guard lock(g_Track);
            auto bound = g_Bound.find(cmd);
            if (g_Pending && bound != g_Bound.end() && IsCarrier(*g_Pending, bound->second))
            {
                program = std::move(g_Pending);
                g_ArmedCount = 0;
                carrier = bound->second;
                g_Counters[3]++;
            }
        }
        if (program && SwapDispatch(cmd, *program, carrier, g_PendingWidth, g_PendingHeight, x, y, z)) return;
    }
    Real(realCmdDispatch, g_Device, "vkCmdDispatch")(cmd, x, y, z);
}

void UNITY_INTERFACE_API OnDeviceEvent(UnityGfxDeviceEventType type)
{
    if (type != kUnityGfxDeviceEventInitialize) return;
    UnityGfxRenderer renderer = g_Gfx->GetRenderer();
    Log(false, "Graphics device initialized: renderer %d, status 0x%x", renderer, g_Status);
    if (renderer != kUnityGfxRendererVulkan || !g_Vk || !g_Rt) return;
    UnityVulkanInstance vi = g_Vk->Instance();
    if (vi.device != g_Device) { Log(true, "Unity's device %p is not the one created with ray query (%p)", (void*)vi.device, (void*)g_Device); return; }
    if (!realGDPA) realGDPA = (PFN_vkGetDeviceProcAddr)realGIPA(g_Instance, "vkGetDeviceProcAddr");
    if (!realCreateBuffer) realCreateBuffer = (PFN_vkCreateBuffer)realGDPA(g_Device, "vkCreateBuffer");
    if (!realAllocateMemory) realAllocateMemory = (PFN_vkAllocateMemory)realGDPA(g_Device, "vkAllocateMemory");
    bool missing = false;
#define LOAD(n) n = (PFN_##n)realGDPA(g_Device, #n); if (!n) { Log(true, "Missing " #n); missing = true; }
    DEVICE_FUNCTIONS(LOAD)
    if (missing) return;
    ((PFN_vkGetPhysicalDeviceMemoryProperties)realGIPA(g_Instance, "vkGetPhysicalDeviceMemoryProperties"))(g_Phys, &g_MemoryProps);
    VkPhysicalDeviceAccelerationStructurePropertiesKHR asProps{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_ACCELERATION_STRUCTURE_PROPERTIES_KHR};
    VkPhysicalDeviceProperties2 props{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PROPERTIES_2, &asProps};
    ((PFN_vkGetPhysicalDeviceProperties2)realGIPA(g_Instance, "vkGetPhysicalDeviceProperties2"))(g_Phys, &props);
    g_ScratchAlignment = asProps.minAccelerationStructureScratchOffsetAlignment ? asProps.minAccelerationStructureScratchOffsetAlignment : 256;
    g_EventId = g_Gfx->ReserveEventIDRange(3);
    g_BuildEventId = g_EventId + 1;
    g_ArmEventId = g_EventId + 2;
    UnityVulkanPluginEventConfig config{kUnityVulkanRenderPass_EnsureOutside, kUnityVulkanGraphicsQueueAccess_DontCare,
        kUnityVulkanEventConfigFlag_EnsurePreviousFrameSubmission | kUnityVulkanEventConfigFlag_ModifiesCommandBuffersState};
    g_Vk->ConfigureEvent(g_EventId, &config);
    g_Vk->ConfigureEvent(g_BuildEventId, &config);
    // Arming must happen outside a render pass: inside one, Unity records into a secondary command buffer, but the dispatch goes to the
    // primary. The flag makes Unity rebind its pipeline, so the bind hook sees the carrier.
    UnityVulkanPluginEventConfig arm{kUnityVulkanRenderPass_EnsureOutside, kUnityVulkanGraphicsQueueAccess_DontCare,
        kUnityVulkanEventConfigFlag_ModifiesCommandBuffersState};
    g_Vk->ConfigureEvent(g_ArmEventId, &arm);
    g_Status |= S_DeviceReady;
    Log(false, "Ray query device ready on %s (event %d)", props.properties.deviceName, g_EventId);
}
}

extern "C"
{
UNITY_INTERFACE_EXPORT void UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* unity)
{
    g_Unity = unity;
    g_Log = unity->Get<IUnityLog>();
    g_Gfx = unity->Get<IUnityGraphics>();
    g_Vk = unity->Get<IUnityGraphicsVulkan>();
    g_Status |= S_Loaded;
    if (g_Vk && g_Vk->InterceptInitialization(InitCallback, nullptr)) g_Status |= S_InterceptRegistered;
    Log(false, "UnityPluginLoad: vulkan interface %s, interception %s", g_Vk ? "found" : "missing",
        (g_Status & S_InterceptRegistered) ? "registered" : "not registered");
    g_Gfx->RegisterDeviceEventCallback(OnDeviceEvent);
    if (g_Gfx->GetRenderer() != kUnityGfxRendererNull) OnDeviceEvent(kUnityGfxDeviceEventInitialize);
}

UNITY_INTERFACE_EXPORT void UNITY_INTERFACE_API UnityPluginUnload() { if (g_Gfx) g_Gfx->UnregisterDeviceEventCallback(OnDeviceEvent); }

UNITY_INTERFACE_EXPORT uint32_t IVRT_GetStatus() { return g_Status; }
UNITY_INTERFACE_EXPORT const char* IVRT_GetError() { return g_Error.c_str(); }
UNITY_INTERFACE_EXPORT int IVRT_GetTraceEventId() { return g_EventId; }
UNITY_INTERFACE_EXPORT uint64_t IVRT_GetTraceCount() { return g_TraceCount; }
UNITY_INTERFACE_EXPORT UnityRenderingEventAndData IVRT_GetTraceCallback() { return OnTrace; }
UNITY_INTERFACE_EXPORT int IVRT_GetTraceDescSize() { return (int)sizeof(TraceDesc); }
UNITY_INTERFACE_EXPORT int IVRT_GetSceneDescSizes() { return (int)(sizeof(MeshDesc) << 16 | sizeof(GeometryDesc) << 8 | sizeof(InstanceDesc)); }
UNITY_INTERFACE_EXPORT void IVRT_GetCounters(uint64_t* out) { for (int i = 0; i < 6; i++) out[i] = g_Counters[i]; }
UNITY_INTERFACE_EXPORT void IVRT_TableSetTexture(int slot, void* texture)
{
    std::lock_guard lock(g_SceneLock);
    g_TableWrites.push_back({slot, 0, texture});
}

UNITY_INTERFACE_EXPORT void IVRT_TableSetBuffer(int slot, void* buffer, uint32_t)
{
    std::lock_guard lock(g_SceneLock);
    g_TableWrites.push_back({slot, 1, buffer});
}

UNITY_INTERFACE_EXPORT void IVRT_TableClear(int slot)
{
    std::lock_guard lock(g_SceneLock);
    g_TableWrites.push_back({slot, 2, nullptr});
}

UNITY_INTERFACE_EXPORT void IVRT_SetScene(const MeshDesc* meshes, int meshCount, const GeometryDesc* geometries, int geometryCount,
    const InstanceDesc* instances, int instanceCount)
{
    std::lock_guard lock(g_SceneLock);
    g_Scene.meshes.assign(meshes, meshes + meshCount);
    g_Scene.geometries.assign(geometries, geometries + geometryCount);
    g_Scene.instances.assign(instances, instances + instanceCount);
}

UNITY_INTERFACE_EXPORT int IVRT_GetBuildEventId() { return g_BuildEventId; }
UNITY_INTERFACE_EXPORT UnityRenderingEventAndData IVRT_GetBuildCallback() { return OnBuild; }
UNITY_INTERFACE_EXPORT int IVRT_GetArmEventId() { return g_ArmEventId; }
UNITY_INTERFACE_EXPORT UnityRenderingEventAndData IVRT_GetArmCallback() { return OnArm; }

UNITY_INTERFACE_EXPORT uintptr_t IVRT_CreateProgram(const uint32_t* code, int bytes, const char* entry)
{
    auto program = std::make_shared<Program>();
    program->spirv.assign(code, code + bytes / 4);
    program->entry = entry;
    std::lock_guard lock(g_Track);
    uintptr_t handle = g_NextProgram++;
    g_Programs[handle] = program;
    return handle;
}

UNITY_INTERFACE_EXPORT uint64_t IVRT_GetProgramDispatches(uintptr_t handle)
{
    std::lock_guard lock(g_Track);
    auto it = g_Programs.find(handle);
    return it != g_Programs.end() ? it->second->dispatches : 0;
}

UNITY_INTERFACE_EXPORT int IVRT_GetProgramError(uintptr_t handle, char* buffer, int size)
{
    std::lock_guard lock(g_Track);
    auto it = g_Programs.find(handle);
    std::string error = it != g_Programs.end() ? it->second->error : "unknown program";
    snprintf(buffer, size, "%s", error.c_str());
    return (int)error.size();
}
}
