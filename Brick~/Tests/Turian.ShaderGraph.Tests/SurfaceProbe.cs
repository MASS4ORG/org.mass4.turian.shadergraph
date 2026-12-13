using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace Turian.ShaderGraph.Tests;

/// <summary>
/// Runs the generated surface function on a headless Vulkan device, one invocation per sample point, and reads the
/// surface values back. Test-only: the game runs the fragment shader the same surface compiles into, never this probe.
/// </summary>
internal sealed unsafe class SurfaceProbe : IDisposable
{
    /// <summary>Samples per dispatch group; the sample list is padded to a multiple of this.</summary>
    public const int GroupSize = 64;

    readonly Vk vk = Vk.GetApi();
    readonly Instance instance;
    readonly PhysicalDevice physical;
    readonly Device device;
    readonly Queue queue;
    readonly uint queueFamily;
    readonly CommandPool commandPool;

    /// <summary>Creates a headless compute device, or throws when the machine has no Vulkan driver.</summary>
    /// <exception cref="InvalidOperationException">No device with a compute queue is available.</exception>
    public SurfaceProbe()
    {
        var appInfo = new InstanceCreateInfo { SType = StructureType.InstanceCreateInfo };
        Check(vk.CreateInstance(in appInfo, null, out instance), "create instance");

        uint deviceCount = 0;
        _ = vk.EnumeratePhysicalDevices(instance, &deviceCount, null);
        if (deviceCount == 0)
        {
            throw new InvalidOperationException("No Vulkan physical device is available.");
        }

        var devices = new PhysicalDevice[deviceCount];
        fixed (PhysicalDevice* list = devices)
        {
            _ = vk.EnumeratePhysicalDevices(instance, &deviceCount, list);
        }

        physical = devices[0];
        queueFamily = FindComputeFamily(physical);

        var priority = 1f;
        var queueInfo = new DeviceQueueCreateInfo
        {
            SType = StructureType.DeviceQueueCreateInfo,
            QueueFamilyIndex = queueFamily,
            QueueCount = 1,
            PQueuePriorities = &priority,
        };
        var deviceInfo = new DeviceCreateInfo
        {
            SType = StructureType.DeviceCreateInfo,
            QueueCreateInfoCount = 1,
            PQueueCreateInfos = &queueInfo,
        };
        Check(vk.CreateDevice(physical, in deviceInfo, null, out device), "create device");
        vk.GetDeviceQueue(device, queueFamily, 0, out queue);

        var poolInfo = new CommandPoolCreateInfo
        {
            SType = StructureType.CommandPoolCreateInfo,
            QueueFamilyIndex = queueFamily,
        };
        Check(vk.CreateCommandPool(device, in poolInfo, null, out commandPool), "create command pool");
    }

    /// <summary>Runs the compute entry point <c>csProbe</c> of the SPIR-V over the samples and returns each result.</summary>
    /// <remarks>The shader reads three float4 per sample (uv with the time in z, position, normal) and writes three float4.</remarks>
    public SurfaceValues[] Run(byte[] spirv, IReadOnlyList<SurfaceSample> samples) =>
        Decode(Execute(spirv, samples), samples.Count);

    /// <summary>Runs the offset probe of a generated vertex offset over the samples and returns each offset.</summary>
    public Vector3[] RunOffsets(byte[] spirv, IReadOnlyList<SurfaceSample> samples)
    {
        var output = Execute(spirv, samples);
        return Enumerable.Range(0, samples.Count)
            .Select(i => new Vector3(output[i * 12], output[(i * 12) + 1], output[(i * 12) + 2]))
            .ToArray();
    }

    float[] Execute(byte[] spirv, IReadOnlyList<SurfaceSample> samples)
    {
        ArgumentNullException.ThrowIfNull(spirv);
        var padded = samples.Count + ((GroupSize - (samples.Count % GroupSize)) % GroupSize);
        var input = new float[padded * 12];
        for (var i = 0; i < padded; i++)
        {
            var sample = samples[Math.Min(i, samples.Count - 1)];
            var at = i * 12;
            input[at] = sample.Uv.X;
            input[at + 1] = sample.Uv.Y;
            input[at + 2] = sample.Time;
            input[at + 4] = sample.Position.X;
            input[at + 5] = sample.Position.Y;
            input[at + 6] = sample.Position.Z;
            input[at + 8] = sample.Normal.X;
            input[at + 9] = sample.Normal.Y;
            input[at + 10] = sample.Normal.Z;
        }

        var inputBytes = (ulong)(input.Length * sizeof(float));
        var outputBytes = (ulong)(padded * 3 * 16);
        var inputBuffer = CreateBuffer(inputBytes, out var inputMemory);
        var outputBuffer = CreateBuffer(outputBytes, out var outputMemory);
        var shader = CreateModule(spirv);
        var layout = CreateLayout();
        var pipeline = CreatePipeline(shader, layout);
        var pool = CreateDescriptorPool();
        var set = CreateDescriptorSet(pool, inputBuffer, inputBytes, outputBuffer, outputBytes);
        try
        {
            Upload(inputMemory, input);
            Dispatch(pipeline, layout, set, (uint)(padded / GroupSize));
            return Download(outputMemory, padded * 12);
        }
        finally
        {
            vk.DestroyDescriptorPool(device, pool, null);
            vk.DestroyPipeline(device, pipeline, null);
            vk.DestroyPipelineLayout(device, layout, null);
            vk.DestroyDescriptorSetLayout(device, descriptorSetLayout, null);
            vk.DestroyShaderModule(device, shader, null);
            vk.DestroyBuffer(device, inputBuffer, null);
            vk.FreeMemory(device, inputMemory, null);
            vk.DestroyBuffer(device, outputBuffer, null);
            vk.FreeMemory(device, outputMemory, null);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        vk.DestroyCommandPool(device, commandPool, null);
        vk.DestroyDevice(device, null);
        vk.DestroyInstance(instance, null);
    }

    static SurfaceValues[] Decode(float[] output, int count)
    {
        var values = new SurfaceValues[count];
        for (var i = 0; i < count; i++)
        {
            var at = i * 12;
            values[i] = new SurfaceValues(
                new Vector3(output[at], output[at + 1], output[at + 2]),
                output[at + 3],
                output[at + 4],
                output[at + 5],
                new Vector3(output[at + 8], output[at + 9], output[at + 10]),
                output[at + 6]);
        }

        return values;
    }

    uint FindComputeFamily(PhysicalDevice device)
    {
        uint count = 0;
        vk.GetPhysicalDeviceQueueFamilyProperties(device, &count, null);
        var families = new QueueFamilyProperties[count];
        fixed (QueueFamilyProperties* list = families)
        {
            vk.GetPhysicalDeviceQueueFamilyProperties(device, &count, list);
        }

        for (var i = 0; i < families.Length; i++)
        {
            if ((families[i].QueueFlags & QueueFlags.ComputeBit) != 0)
            {
                return (uint)i;
            }
        }

        throw new InvalidOperationException("No Vulkan queue family supports compute.");
    }

    DescriptorSetLayout descriptorSetLayout;

    Buffer CreateBuffer(ulong size, out DeviceMemory memory)
    {
        var info = new BufferCreateInfo
        {
            SType = StructureType.BufferCreateInfo,
            Size = size,
            Usage = BufferUsageFlags.StorageBufferBit,
            SharingMode = SharingMode.Exclusive,
        };
        Check(vk.CreateBuffer(device, in info, null, out var buffer), "create buffer");
        vk.GetBufferMemoryRequirements(device, buffer, out var requirements);
        var allocate = new MemoryAllocateInfo
        {
            SType = StructureType.MemoryAllocateInfo,
            AllocationSize = requirements.Size,
            MemoryTypeIndex = FindMemoryType(requirements.MemoryTypeBits),
        };
        Check(vk.AllocateMemory(device, in allocate, null, out memory), "allocate buffer memory");
        Check(vk.BindBufferMemory(device, buffer, memory, 0), "bind buffer memory");
        return buffer;
    }

    uint FindMemoryType(uint typeBits)
    {
        vk.GetPhysicalDeviceMemoryProperties(physical, out var properties);
        const MemoryPropertyFlags wanted = MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit;
        for (var i = 0u; i < properties.MemoryTypeCount; i++)
        {
            if ((typeBits & (1u << (int)i)) != 0 &&
                (properties.MemoryTypes[(int)i].PropertyFlags & wanted) == wanted)
            {
                return i;
            }
        }

        throw new InvalidOperationException("No host-visible coherent Vulkan memory type is available.");
    }

    ShaderModule CreateModule(byte[] spirv)
    {
        fixed (byte* code = spirv)
        {
            var info = new ShaderModuleCreateInfo
            {
                SType = StructureType.ShaderModuleCreateInfo,
                CodeSize = (nuint)spirv.Length,
                PCode = (uint*)code,
            };
            Check(vk.CreateShaderModule(device, in info, null, out var module), "create shader module");
            return module;
        }
    }

    PipelineLayout CreateLayout()
    {
        var bindings = stackalloc DescriptorSetLayoutBinding[2];
        bindings[0] = new DescriptorSetLayoutBinding
        {
            Binding = 0,
            DescriptorType = DescriptorType.StorageBuffer,
            DescriptorCount = 1,
            StageFlags = ShaderStageFlags.ComputeBit,
        };
        bindings[1] = new DescriptorSetLayoutBinding
        {
            Binding = 1,
            DescriptorType = DescriptorType.StorageBuffer,
            DescriptorCount = 1,
            StageFlags = ShaderStageFlags.ComputeBit,
        };
        var setInfo = new DescriptorSetLayoutCreateInfo
        {
            SType = StructureType.DescriptorSetLayoutCreateInfo,
            BindingCount = 2,
            PBindings = bindings,
        };
        Check(vk.CreateDescriptorSetLayout(device, in setInfo, null, out descriptorSetLayout), "create set layout");

        var layoutSet = descriptorSetLayout;
        var layoutInfo = new PipelineLayoutCreateInfo
        {
            SType = StructureType.PipelineLayoutCreateInfo,
            SetLayoutCount = 1,
            PSetLayouts = &layoutSet,
        };
        Check(vk.CreatePipelineLayout(device, in layoutInfo, null, out var layout), "create pipeline layout");
        return layout;
    }

    Pipeline CreatePipeline(ShaderModule shader, PipelineLayout layout)
    {
        // Slang emits the entry point under the Vulkan name "main", whatever the Slang function is called.
        var name = SilkMarshal.StringToPtr("main");
        try
        {
            var stage = new PipelineShaderStageCreateInfo
            {
                SType = StructureType.PipelineShaderStageCreateInfo,
                Stage = ShaderStageFlags.ComputeBit,
                Module = shader,
                PName = (byte*)name,
            };
            var info = new ComputePipelineCreateInfo
            {
                SType = StructureType.ComputePipelineCreateInfo,
                Stage = stage,
                Layout = layout,
            };
            Check(vk.CreateComputePipelines(device, default, 1, in info, null, out var pipeline), "create pipeline");
            return pipeline;
        }
        finally
        {
            SilkMarshal.Free(name);
        }
    }

    DescriptorPool CreateDescriptorPool()
    {
        var size = new DescriptorPoolSize { Type = DescriptorType.StorageBuffer, DescriptorCount = 2 };
        var info = new DescriptorPoolCreateInfo
        {
            SType = StructureType.DescriptorPoolCreateInfo,
            MaxSets = 1,
            PoolSizeCount = 1,
            PPoolSizes = &size,
        };
        Check(vk.CreateDescriptorPool(device, in info, null, out var pool), "create descriptor pool");
        return pool;
    }

    DescriptorSet CreateDescriptorSet(
        DescriptorPool pool,
        Buffer input,
        ulong inputBytes,
        Buffer output,
        ulong outputBytes)
    {
        var setLayout = descriptorSetLayout;
        var allocate = new DescriptorSetAllocateInfo
        {
            SType = StructureType.DescriptorSetAllocateInfo,
            DescriptorPool = pool,
            DescriptorSetCount = 1,
            PSetLayouts = &setLayout,
        };
        Check(vk.AllocateDescriptorSets(device, in allocate, out var set), "allocate descriptor set");

        var inputInfo = new DescriptorBufferInfo { Buffer = input, Offset = 0, Range = inputBytes };
        var outputInfo = new DescriptorBufferInfo { Buffer = output, Offset = 0, Range = outputBytes };
        var writes = stackalloc WriteDescriptorSet[2];
        writes[0] = new WriteDescriptorSet
        {
            SType = StructureType.WriteDescriptorSet,
            DstSet = set,
            DstBinding = 0,
            DescriptorCount = 1,
            DescriptorType = DescriptorType.StorageBuffer,
            PBufferInfo = &inputInfo,
        };
        writes[1] = new WriteDescriptorSet
        {
            SType = StructureType.WriteDescriptorSet,
            DstSet = set,
            DstBinding = 1,
            DescriptorCount = 1,
            DescriptorType = DescriptorType.StorageBuffer,
            PBufferInfo = &outputInfo,
        };
        vk.UpdateDescriptorSets(device, 2, writes, 0, null);
        return set;
    }

    void Upload(DeviceMemory memory, float[] values)
    {
        void* mapped = null;
        Check(vk.MapMemory(device, memory, 0, (ulong)(values.Length * sizeof(float)), 0, &mapped), "map input");
        values.AsSpan().CopyTo(new Span<float>(mapped, values.Length));
        vk.UnmapMemory(device, memory);
    }

    float[] Download(DeviceMemory memory, int floats)
    {
        void* mapped = null;
        Check(vk.MapMemory(device, memory, 0, (ulong)(floats * sizeof(float)), 0, &mapped), "map output");
        var result = new float[floats];
        new Span<float>(mapped, floats).CopyTo(result);
        vk.UnmapMemory(device, memory);
        return result;
    }

    void Dispatch(Pipeline pipeline, PipelineLayout layout, DescriptorSet set, uint groups)
    {
        var allocate = new CommandBufferAllocateInfo
        {
            SType = StructureType.CommandBufferAllocateInfo,
            CommandPool = commandPool,
            Level = CommandBufferLevel.Primary,
            CommandBufferCount = 1,
        };
        Check(vk.AllocateCommandBuffers(device, in allocate, out var commands), "allocate command buffer");

        var begin = new CommandBufferBeginInfo
        {
            SType = StructureType.CommandBufferBeginInfo,
            Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
        };
        Check(vk.BeginCommandBuffer(commands, in begin), "begin command buffer");
        vk.CmdBindPipeline(commands, PipelineBindPoint.Compute, pipeline);
        vk.CmdBindDescriptorSets(commands, PipelineBindPoint.Compute, layout, 0, 1, in set, 0, null);
        vk.CmdDispatch(commands, groups, 1, 1);
        Check(vk.EndCommandBuffer(commands), "end command buffer");

        var fenceInfo = new FenceCreateInfo { SType = StructureType.FenceCreateInfo };
        Check(vk.CreateFence(device, in fenceInfo, null, out var fence), "create fence");
        var submit = new SubmitInfo
        {
            SType = StructureType.SubmitInfo,
            CommandBufferCount = 1,
            PCommandBuffers = &commands,
        };
        Check(vk.QueueSubmit(queue, 1, in submit, fence), "submit");
        Check(vk.WaitForFences(device, 1, in fence, Vk.True, ulong.MaxValue), "wait for fence");
        vk.DestroyFence(device, fence, null);
        vk.FreeCommandBuffers(device, commandPool, 1, in commands);
    }

    static void Check(Result result, string action)
    {
        if (result != Result.Success)
        {
            throw new InvalidOperationException($"Vulkan failed to {action}: {result}.");
        }
    }
}
