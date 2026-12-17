using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Core;
using Silk.NET.Core.Native;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;
using Silk.NET.Windowing;
using OpenBlock.World;
using OpenBlock.Mods;
using VulkanImage = Silk.NET.Vulkan.Image;
using VulkanBuffer = Silk.NET.Vulkan.Buffer;
using VulkanSemaphore = Silk.NET.Vulkan.Semaphore;

namespace OpenBlock.Graphics.Vulkan;

internal sealed unsafe partial class VulkanVoxelRenderer : IDisposable
{
    private readonly int SceneChunkRadius = GameSettings.Current.ViewDistance;
    private readonly PlayerMovement _movement;
    private static readonly string SwapchainExtension = KhrSwapchain.ExtensionName;
    private readonly IWindow _window;
    private readonly VoxelWorld _world;
    private readonly IKeyboard _keyboard;
    private readonly IMouse _mouse;
    private readonly ModLoader _mods;
    private readonly Dictionary<ChunkPosition, ChunkBuffer> _meshes = new();
    private readonly ChunkBuffer _skyTriangle = new();
    private readonly List<OverlayVertex> _overlayVertices = new(HudCapacity);
    private bool _overlayDirty = true;
    private ChunkPosition _renderedChunkCenter;
    private Vector3 _cameraPosition;
    private float _cameraYaw;
    private float _cameraPitch;
    private Vector2 _lastMousePosition;
    private bool _hasMousePosition;
    private bool _cursorCaptured;
    private bool _isFlying = true;
    private bool _wasFlightTogglePressed;
    private bool _pendingBreak;
    private bool _pendingPlace;
    private BlockType SelectedBlock => _world.Inventory.SelectedBlock;

    private Vk _vk = null!;
    private KhrSurface _surfaceApi = null!;
    private KhrSwapchain _swapchainApi = null!;
    private Instance _instance;
    private SurfaceKHR _surface;
    private PhysicalDevice _physicalDevice;
    private Device _device;
    private Queue _graphicsQueue;
    private Queue _presentQueue;
    private QueueFamilies _queueFamilies;

    private SwapchainKHR _swapchain;
    private VulkanImage[] _swapchainImages = [];
    private Format _swapchainFormat;
    private Extent2D _swapchainExtent;
    private ImageView[] _imageViews = [];
    private Format _depthFormat;
    private VulkanImage _depthImage;
    private DeviceMemory _depthMemory;
    private ImageView _depthView;
    private RenderPass _renderPass;
    private PipelineLayout _pipelineLayout;
    private Pipeline _graphicsPipeline;
    private Pipeline _crosshairPipeline;
    private Framebuffer[] _framebuffers = [];
    private CommandPool _commandPool;
    private CommandBuffer[] _commandBuffers = [];

    private VulkanBuffer _overlayVertexBuffer;
    private DeviceMemory _overlayVertexMemory;
    private VulkanSemaphore _imageAvailable;
    private VulkanSemaphore _renderFinished;
    private Fence _frameFence;
    private bool _disposed;

    public VulkanVoxelRenderer(IWindow window, VoxelWorld world, IKeyboard keyboard, IMouse mouse, ModLoader mods)
    {
        _window = window;
        _world = world;
        _movement = new PlayerMovement(world);
        _keyboard = keyboard;
        _mouse = mouse;
        _mods = mods;
        _world.BlockChanged += OnPluginWorldBlockChanged;
        Vector3 target = new(8f, 13f, 8f);
        Vector3 eyeOffset = Vector3.Normalize(new Vector3(1.25f, 0.92f, 1.35f)) * 49f;
        _cameraPosition = target + eyeOffset;
        Vector3 initialDirection = Vector3.Normalize(target - _cameraPosition);
        _cameraYaw = MathF.Atan2(initialDirection.Z, initialDirection.X);
        _cameraPitch = MathF.Asin(initialDirection.Y);
        // Start above the highest solid surface, including tall peaks and trees.
        for (int y = VoxelChunk.Height - 1; y >= 0; y--)
        {
            if (_world.GetBlock((int)_cameraPosition.X, y, (int)_cameraPosition.Z) == BlockType.Air) continue;
            _cameraPosition.Y = Math.Max(_cameraPosition.Y, y + 5);
            break;
        }
        if (world.View is PlayerView saved)
        {
            _cameraPosition = new(saved.X, saved.Y, saved.Z);
            _cameraYaw = saved.Yaw;
            _cameraPitch = saved.Pitch;
            _isFlying = saved.Flying;
            if (!_isFlying) MoveOutOfSolidBlocks();
        }
        if (world.Simulation.State.Survival && _isFlying)
        {
            _isFlying=false;
            MoveOutOfSolidBlocks();
        }
        _renderedChunkCenter = GetCameraChunkCenter();
        _mouse.MouseMove += OnMouseMove;
        _mouse.MouseDown += OnMouseDown;
        _mouse.MouseUp += OnMouseUp;
        _mouse.Scroll += OnScroll;
        _keyboard.KeyDown += OnKeyDown;
        _keyboard.KeyUp += OnKeyUp;
        _window.FocusChanged += OnFocusChanged;
        CaptureCursor();
        Console.WriteLine($"Camera mode: {(_isFlying ? "Fly" : "Walk")}. Press F to switch.");

        try
        {
            InitializeVulkan();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Update(double deltaTime)
    {
        if (_disposed)
        {
            return;
        }

        if (_world.Connection!=null)
        {
            _cameraPosition.X=Math.Clamp(_cameraPosition.X,-2047,2047);
            _cameraPosition.Z=Math.Clamp(_cameraPosition.Z,-2047,2047);
        }
        _frames++;
        _sample+=deltaTime;
        if (_sample>=1)
        {
            _fps=(int)(_frames/_sample);
            _sample=0;
            _frames=0;
            if (_coordinates || _world.Connection!=null) UpdateOverlayVertices();
        }
        SyncConnection();
        if (_guide) return;
        UpdateTimers(deltaTime);
        if (_packOpen || _consoleOpen || !_cursorCaptured) return;

        if (!double.IsFinite(deltaTime) || deltaTime <= 0) return;
        // Slow software renderers still need to advance movement and simulation.
        deltaTime = Math.Min(deltaTime, .25f);

        _mods.Update(deltaTime);
        AdvanceExploration(deltaTime);
        bool flightTogglePressed = _keyboard.IsKeyPressed(Key.F);
        if (flightTogglePressed && !_wasFlightTogglePressed && !_world.Simulation.State.Survival)
        {
            _isFlying = !_isFlying;
            UpdateOverlayVertices();
            _movement.Reset();
            if (!_isFlying)
            {
                MoveOutOfSolidBlocks();
            }

            Console.WriteLine($"Camera mode: {(_isFlying ? "Fly" : "Walk")}.");
        }

        _wasFlightTogglePressed = flightTogglePressed;
        float frameTime = Math.Min((float)deltaTime, 0.1f);
        Vector3 forward = GetForwardDirection();
        Vector3 horizontalForward = new(forward.X, 0f, forward.Z);
        if (horizontalForward.LengthSquared() < 0.0001f)
        {
            horizontalForward = new Vector3(MathF.Cos(_cameraYaw), 0f, MathF.Sin(_cameraYaw));
        }
        horizontalForward = Vector3.Normalize(horizontalForward);
        Vector3 right = Vector3.Normalize(Vector3.Cross(horizontalForward, Vector3.UnitY));
        Vector3 horizontalMovement = Vector3.Zero;
        if (_keyboard.IsKeyPressed(Key.W)) horizontalMovement += horizontalForward;
        if (_keyboard.IsKeyPressed(Key.S)) horizontalMovement -= horizontalForward;
        if (_keyboard.IsKeyPressed(Key.D)) horizontalMovement += right;
        if (_keyboard.IsKeyPressed(Key.A)) horizontalMovement -= right;

        if (_isFlying)
        {
            UpdateFlyingMovement(horizontalMovement, frameTime);
        }
        else
        {
            UpdateWalkingMovement(horizontalMovement, frameTime);
        }

        if (_world.Connection == null)
        {
            var sim = _world.Simulation;
            var foot = _cameraPosition - Vector3.UnitY * (PlayerMovement.EyeHeight - .05f);
            var liquid = _world.GetBlock((int)MathF.Floor(foot.X),(int)MathF.Floor(foot.Y),(int)MathF.Floor(foot.Z));
            sim.Landing(_cameraPosition,_isFlying,_movement.Collides(_cameraPosition-Vector3.UnitY*.04f),
                liquid is BlockType.Water or BlockType.Flow);
            if (sim.RespawnPending)
            {
                _cameraPosition = sim.Respawn();
                _movement.Reset();
                Notify("HOME / INVENTORY KEPT");
            }
        }
        RememberView();
        UpdateChunkStreaming();
        UpdateActions(frameTime);
        int picked = _world.Simulation.State.Creative ? 0 : _world.AdvanceDrops(_cameraPosition,frameTime);
        if (picked > 0) InventoryChanged($"PICKED UP X{picked}");
        FlushMods();
        if ((_buildMode != 0 || _world.Simulation.Raining) && !_hideHud) UpdateOverlayVertices();
    }

    private void UpdateFlyingMovement(Vector3 horizontalMovement, float deltaTime)
    {
        Vector3 movement = horizontalMovement;
        if (_keyboard.IsKeyPressed(Key.Space)) movement += Vector3.UnitY;
        if (_keyboard.IsKeyPressed(Key.ControlLeft) || _keyboard.IsKeyPressed(Key.ControlRight)) movement -= Vector3.UnitY;

        if (movement.LengthSquared() > 0f)
        {
            movement = Vector3.Normalize(movement);
            float speed = _keyboard.IsKeyPressed(Key.ShiftLeft) ? 30f : 10f;
            _cameraPosition += movement * speed * deltaTime;
            _cameraPosition.Y = Math.Clamp(_cameraPosition.Y, PlayerMovement.EyeHeight + 0.05f, VoxelChunk.Height + 16f);
        }
    }

    private bool _careful;

    private void UpdateWalkingMovement(Vector3 horizontalMovement, float deltaTime)
    {
        bool careful = _keyboard.IsKeyPressed(Key.C);
        if (careful != _careful)
        {
            _careful = careful;
            UpdateOverlayVertices();
        }
        _movement.Move(ref _cameraPosition, horizontalMovement, _keyboard.IsKeyPressed(Key.Space),
            _keyboard.IsKeyPressed(Key.ShiftLeft), deltaTime, careful);
    }

    private void MoveOutOfSolidBlocks()
    {
        if (!_movement.Collides(_cameraPosition))
        {
            return;
        }

        for (int step = 1; step <= VoxelChunk.Height * 4 + 8; step++)
        {
            Vector3 candidate = _cameraPosition + new Vector3(0f, 0.25f * step, 0f);
            if (_movement.Collides(candidate))
            {
                continue;
            }

            _cameraPosition = candidate;
            return;
        }
    }

    public void Render(double deltaTime)
    {
        _ = deltaTime;
        if (_disposed || _device.Handle == 0)
        {
            return;
        }

        Fence frameFence = _frameFence;
        Ensure(_vk.WaitForFences(_device, 1, &frameFence, Vk.True, ulong.MaxValue), "wait for frame fence");

        if (_overlayDirty) UploadHud();
        UploadItems();
        uint imageIndex = 0;
        Result acquireResult = _swapchainApi.AcquireNextImage(
            _device,
            _swapchain,
            ulong.MaxValue,
            _imageAvailable,
            default,
            &imageIndex);

        if (acquireResult == Result.ErrorOutOfDateKhr)
        {
            throw new InvalidOperationException("The Vulkan swapchain became outdated. Restart the window to continue.");
        }

        if (acquireResult != Result.Success && acquireResult != Result.SuboptimalKhr)
        {
            throw new InvalidOperationException($"Could not acquire a swapchain image: {acquireResult}.");
        }

        CommandBuffer commandBuffer = _commandBuffers[imageIndex];
        Ensure(_vk.ResetCommandBuffer(commandBuffer, default), "reset frame command buffer");
        RecordCommandBuffer(commandBuffer, (int)imageIndex, CreateViewProjectionMatrix());

        Ensure(_vk.ResetFences(_device, 1, &frameFence), "reset frame fence");

        SubmitInfo submitInfo = new() { SType = StructureType.SubmitInfo };
        VulkanSemaphore waitSemaphore = _imageAvailable;
        VulkanSemaphore signalSemaphore = _renderFinished;
        PipelineStageFlags waitStage = PipelineStageFlags.ColorAttachmentOutputBit;
        submitInfo.WaitSemaphoreCount = 1;
        submitInfo.PWaitSemaphores = &waitSemaphore;
        submitInfo.PWaitDstStageMask = &waitStage;
        submitInfo.CommandBufferCount = 1;
        submitInfo.PCommandBuffers = &commandBuffer;
        submitInfo.SignalSemaphoreCount = 1;
        submitInfo.PSignalSemaphores = &signalSemaphore;

        Ensure(_vk.QueueSubmit(_graphicsQueue, 1, &submitInfo, frameFence), "submit frame");

        SwapchainKHR swapchain = _swapchain;
        PresentInfoKHR presentInfo = new()
        {
            SType = StructureType.PresentInfoKhr,
            WaitSemaphoreCount = 1,
            PWaitSemaphores = &signalSemaphore,
            SwapchainCount = 1,
            PSwapchains = &swapchain,
            PImageIndices = &imageIndex
        };

        Result presentResult = _swapchainApi.QueuePresent(_presentQueue, &presentInfo);
        if (presentResult != Result.Success && presentResult != Result.SuboptimalKhr)
        {
            throw new InvalidOperationException($"Could not present the frame: {presentResult}.");
        }

        // The prototype uses one frame in flight; waiting here makes reuse of its two
        // binary semaphores straightforward and keeps the first renderer compact.
        Ensure(_vk.QueueWaitIdle(_presentQueue), "wait for presentation queue");
    }

    private void InitializeVulkan()
    {
        _vk = Vk.GetApi();
        CreateInstance();
        CreateSurface();
        SelectPhysicalDevice();
        CreateLogicalDevice();
        CreateSwapchain();
        CreateImageViews();
        CreateDepthResources();
        CreateRenderPass();
        CreateGraphicsPipeline();
        CreateCrosshairPipeline();
        // Negative surface IDs mark the full-screen background in the world shader.
        Upload(_skyTriangle,
        [
            new(new(-1, -1, 0), default, -1, default),
            new(new( 3, -1, 0), default, -1, default),
            new(new(-1,  3, 0), default, -1, default)
        ]);
        StreamMeshes();
        CreateCrosshairVertexBuffer();
        CreateFramebuffers();
        CreateCommandPool();
        CreateCommandBuffers();
        CreateSynchronizationObjects();

        Console.WriteLine("Vulkan renderer ready.");
        Console.WriteLine($"Voxel scene: {_meshes.Values.Sum(m => (long)m.Count) / 3:N0} triangles from seed {_world.Seed}");
    }

    private void CreateInstance()
    {
        byte** requiredExtensions = _window.VkSurface!.GetRequiredExtensions(out uint extensionCount);
        ApplicationInfo applicationInfo = new()
        {
            SType = StructureType.ApplicationInfo,
            ApplicationVersion = new Version32(1, 0, 0),
            EngineVersion = new Version32(1, 0, 0),
            ApiVersion = Vk.Version10
        };

        InstanceCreateInfo createInfo = new()
        {
            SType = StructureType.InstanceCreateInfo,
            PApplicationInfo = &applicationInfo,
            EnabledExtensionCount = extensionCount,
            PpEnabledExtensionNames = requiredExtensions
        };

        Instance createdInstance;
        Ensure(_vk.CreateInstance(&createInfo, null, &createdInstance), "create Vulkan instance");
        _instance = createdInstance;
        _vk.CurrentInstance = _instance;

        if (!_vk.TryGetInstanceExtension(_instance, out _surfaceApi))
        {
            throw new NotSupportedException("The Vulkan KHR surface extension is unavailable.");
        }
    }

    private void CreateSurface()
    {
        _surface = _window.VkSurface!.Create<AllocationCallbacks>(_instance.ToHandle(), null).ToSurface();
    }

    private void SelectPhysicalDevice()
    {
        IReadOnlyCollection<PhysicalDevice> devices = _vk.GetPhysicalDevices(_instance);
        foreach (PhysicalDevice device in devices)
        {
            if (!_vk.IsDeviceExtensionPresent(device, SwapchainExtension))
            {
                continue;
            }

            QueueFamilies? families = FindQueueFamilies(device);
            if (families is null || !HasSwapchainFormats(device))
            {
                continue;
            }

            _physicalDevice = device;
            _queueFamilies = families.Value;
            return;
        }

        throw new NotSupportedException("No Vulkan graphics device with swapchain presentation support was found.");
    }

    private QueueFamilies? FindQueueFamilies(PhysicalDevice device)
    {
        uint count = 0;
        _vk.GetPhysicalDeviceQueueFamilyProperties(device, &count, null);
        if (count == 0)
        {
            return null;
        }

        QueueFamilyProperties[] properties = new QueueFamilyProperties[count];
        fixed (QueueFamilyProperties* propertyPointer = properties)
        {
            _vk.GetPhysicalDeviceQueueFamilyProperties(device, &count, propertyPointer);
        }

        uint? graphicsFamily = null;
        uint? presentFamily = null;
        for (uint index = 0; index < count; index++)
        {
            if ((properties[index].QueueFlags & QueueFlags.GraphicsBit) != 0)
            {
                graphicsFamily ??= index;
            }

            if (_surfaceApi.GetPhysicalDeviceSurfaceSupport(device, index, _surface, out Bool32 supported) == Result.Success &&
                supported == Vk.True)
            {
                presentFamily ??= index;
            }

            if (graphicsFamily.HasValue && presentFamily.HasValue)
            {
                return new QueueFamilies(graphicsFamily.Value, presentFamily.Value);
            }
        }

        return null;
    }

    private bool HasSwapchainFormats(PhysicalDevice device)
    {
        uint formatCount = 0;
        if (_surfaceApi.GetPhysicalDeviceSurfaceFormats(device, _surface, &formatCount, null) != Result.Success || formatCount == 0)
        {
            return false;
        }

        uint presentModeCount = 0;
        return _surfaceApi.GetPhysicalDeviceSurfacePresentModes(device, _surface, &presentModeCount, null) == Result.Success &&
               presentModeCount > 0;
    }

    private void CreateLogicalDevice()
    {
        uint[] familyIndices = _queueFamilies.Graphics == _queueFamilies.Present
            ? [_queueFamilies.Graphics]
            : [_queueFamilies.Graphics, _queueFamilies.Present];
        float queuePriority = 1f;
        DeviceQueueCreateInfo* queueInfos = stackalloc DeviceQueueCreateInfo[familyIndices.Length];

        for (int index = 0; index < familyIndices.Length; index++)
        {
            queueInfos[index] = new DeviceQueueCreateInfo
            {
                SType = StructureType.DeviceQueueCreateInfo,
                QueueFamilyIndex = familyIndices[index],
                QueueCount = 1,
                PQueuePriorities = &queuePriority
            };
        }

        PhysicalDeviceFeatures features = default;
        byte* swapchainName = (byte*)SilkMarshal.StringToPtr(SwapchainExtension);
        byte** extensionNames = stackalloc byte*[1];
        extensionNames[0] = swapchainName;

        DeviceCreateInfo createInfo = new()
        {
            SType = StructureType.DeviceCreateInfo,
            QueueCreateInfoCount = (uint)familyIndices.Length,
            PQueueCreateInfos = queueInfos,
            PEnabledFeatures = &features,
            EnabledExtensionCount = 1,
            PpEnabledExtensionNames = extensionNames
        };

        Device createdDevice;
        Result result = _vk.CreateDevice(_physicalDevice, &createInfo, null, &createdDevice);
        SilkMarshal.Free((nint)swapchainName);
        Ensure(result, "create Vulkan device");

        _device = createdDevice;
        _vk.CurrentDevice = _device;
        _vk.GetDeviceQueue(_device, _queueFamilies.Graphics, 0, out _graphicsQueue);
        _vk.GetDeviceQueue(_device, _queueFamilies.Present, 0, out _presentQueue);

        if (!_vk.TryGetDeviceExtension(_instance, _device, out _swapchainApi))
        {
            throw new NotSupportedException("The Vulkan KHR swapchain extension is unavailable on the selected device.");
        }
    }

    private void CreateSwapchain()
    {
        _surfaceApi.GetPhysicalDeviceSurfaceCapabilities(_physicalDevice, _surface, out SurfaceCapabilitiesKHR capabilities);
        SurfaceFormatKHR[] formats = GetSurfaceFormats();
        PresentModeKHR[] presentModes = GetPresentModes();

        SurfaceFormatKHR surfaceFormat = formats.FirstOrDefault(
            item => item.Format == Format.B8G8R8A8Unorm && item.ColorSpace == ColorSpaceKHR.SpaceSrgbNonlinearKhr);
        if (surfaceFormat.Format == Format.Undefined)
        {
            surfaceFormat = formats[0];
        }

        PresentModeKHR presentMode = presentModes.Contains(PresentModeKHR.MailboxKhr)
            ? PresentModeKHR.MailboxKhr
            : PresentModeKHR.FifoKhr;

        Extent2D extent = capabilities.CurrentExtent;
        if (extent.Width == uint.MaxValue)
        {
            Vector2D<int> frameSize = _window.FramebufferSize;
            extent.Width = (uint)Math.Clamp(frameSize.X, (int)capabilities.MinImageExtent.Width, (int)capabilities.MaxImageExtent.Width);
            extent.Height = (uint)Math.Clamp(frameSize.Y, (int)capabilities.MinImageExtent.Height, (int)capabilities.MaxImageExtent.Height);
        }

        uint imageCount = capabilities.MinImageCount + 1;
        if (capabilities.MaxImageCount > 0 && imageCount > capabilities.MaxImageCount)
        {
            imageCount = capabilities.MaxImageCount;
        }

        uint[] queueFamilyIndices = [_queueFamilies.Graphics, _queueFamilies.Present];
        SwapchainCreateInfoKHR createInfo = new()
        {
            SType = StructureType.SwapchainCreateInfoKhr,
            Surface = _surface,
            MinImageCount = imageCount,
            ImageFormat = surfaceFormat.Format,
            ImageColorSpace = surfaceFormat.ColorSpace,
            ImageExtent = extent,
            ImageArrayLayers = 1,
            ImageUsage = ImageUsageFlags.ColorAttachmentBit,
            PreTransform = capabilities.CurrentTransform,
            CompositeAlpha = CompositeAlphaFlagsKHR.OpaqueBitKhr,
            PresentMode = presentMode,
            Clipped = Vk.True
        };

        if (_queueFamilies.Graphics != _queueFamilies.Present)
        {
            createInfo.ImageSharingMode = SharingMode.Concurrent;
            createInfo.QueueFamilyIndexCount = 2;
            fixed (uint* queueFamilyPointer = queueFamilyIndices)
            {
                createInfo.PQueueFamilyIndices = queueFamilyPointer;
                SwapchainKHR createdSwapchain;
                Ensure(_swapchainApi.CreateSwapchain(_device, &createInfo, null, &createdSwapchain), "create Vulkan swapchain");
                _swapchain = createdSwapchain;
            }
        }
        else
        {
            createInfo.ImageSharingMode = SharingMode.Exclusive;
            SwapchainKHR createdSwapchain;
            Ensure(_swapchainApi.CreateSwapchain(_device, &createInfo, null, &createdSwapchain), "create Vulkan swapchain");
            _swapchain = createdSwapchain;
        }

        uint actualImageCount = 0;
        _swapchainApi.GetSwapchainImages(_device, _swapchain, &actualImageCount, null);
        _swapchainImages = new VulkanImage[actualImageCount];
        fixed (VulkanImage* imagePointer = _swapchainImages)
        {
            Ensure(_swapchainApi.GetSwapchainImages(_device, _swapchain, &actualImageCount, imagePointer), "read swapchain images");
        }

        _swapchainFormat = surfaceFormat.Format;
        _swapchainExtent = extent;
    }

    private SurfaceFormatKHR[] GetSurfaceFormats()
    {
        uint count = 0;
        Ensure(_surfaceApi.GetPhysicalDeviceSurfaceFormats(_physicalDevice, _surface, &count, null), "query surface formats");
        SurfaceFormatKHR[] formats = new SurfaceFormatKHR[count];
        fixed (SurfaceFormatKHR* formatPointer = formats)
        {
            Ensure(_surfaceApi.GetPhysicalDeviceSurfaceFormats(_physicalDevice, _surface, &count, formatPointer), "read surface formats");
        }

        return formats;
    }

    private PresentModeKHR[] GetPresentModes()
    {
        uint count = 0;
        Ensure(_surfaceApi.GetPhysicalDeviceSurfacePresentModes(_physicalDevice, _surface, &count, null), "query present modes");
        PresentModeKHR[] modes = new PresentModeKHR[count];
        fixed (PresentModeKHR* modePointer = modes)
        {
            Ensure(_surfaceApi.GetPhysicalDeviceSurfacePresentModes(_physicalDevice, _surface, &count, modePointer), "read present modes");
        }

        return modes;
    }

    private void CreateImageViews()
    {
        _imageViews = new ImageView[_swapchainImages.Length];
        for (int index = 0; index < _swapchainImages.Length; index++)
        {
            ImageSubresourceRange range = new()
            {
                AspectMask = ImageAspectFlags.ColorBit,
                BaseMipLevel = 0,
                LevelCount = 1,
                BaseArrayLayer = 0,
                LayerCount = 1
            };
            ComponentMapping components = new()
            {
                R = ComponentSwizzle.Identity,
                G = ComponentSwizzle.Identity,
                B = ComponentSwizzle.Identity,
                A = ComponentSwizzle.Identity
            };
            ImageViewCreateInfo createInfo = new()
            {
                SType = StructureType.ImageViewCreateInfo,
                Image = _swapchainImages[index],
                ViewType = ImageViewType.Type2D,
                Format = _swapchainFormat,
                Components = components,
                SubresourceRange = range
            };

            ImageView imageView;
            Ensure(_vk.CreateImageView(_device, &createInfo, null, &imageView), "create swapchain image view");
            _imageViews[index] = imageView;
        }
    }

    private void CreateDepthResources()
    {
        _depthFormat = FindDepthFormat();
        ImageCreateInfo imageInfo = new()
        {
            SType = StructureType.ImageCreateInfo,
            ImageType = ImageType.Type2D,
            Format = _depthFormat,
            Extent = new Extent3D
            {
                Width = _swapchainExtent.Width,
                Height = _swapchainExtent.Height,
                Depth = 1
            },
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = SampleCountFlags.Count1Bit,
            Tiling = ImageTiling.Optimal,
            Usage = ImageUsageFlags.DepthStencilAttachmentBit,
            SharingMode = SharingMode.Exclusive,
            InitialLayout = ImageLayout.Undefined
        };
        VulkanImage depthImage;
        Ensure(_vk.CreateImage(_device, &imageInfo, null, &depthImage), "create depth image");
        _depthImage = depthImage;

        _vk.GetImageMemoryRequirements(_device, _depthImage, out MemoryRequirements requirements);
        PhysicalDeviceMemoryProperties memoryProperties = _vk.GetPhysicalDeviceMemoryProperties(_physicalDevice);
        uint memoryTypeIndex = FindMemoryType(
            requirements.MemoryTypeBits,
            MemoryPropertyFlags.DeviceLocalBit,
            memoryProperties);
        MemoryAllocateInfo allocationInfo = new()
        {
            SType = StructureType.MemoryAllocateInfo,
            AllocationSize = requirements.Size,
            MemoryTypeIndex = memoryTypeIndex
        };
        DeviceMemory depthMemory;
        Ensure(_vk.AllocateMemory(_device, &allocationInfo, null, &depthMemory), "allocate depth memory");
        _depthMemory = depthMemory;
        Ensure(_vk.BindImageMemory(_device, _depthImage, _depthMemory, 0), "bind depth memory");

        ImageAspectFlags aspect = ImageAspectFlags.DepthBit;
        if (_depthFormat is Format.D32SfloatS8Uint or Format.D24UnormS8Uint)
        {
            aspect |= ImageAspectFlags.StencilBit;
        }

        ImageViewCreateInfo viewInfo = new()
        {
            SType = StructureType.ImageViewCreateInfo,
            Image = _depthImage,
            ViewType = ImageViewType.Type2D,
            Format = _depthFormat,
            SubresourceRange = new ImageSubresourceRange
            {
                AspectMask = aspect,
                BaseMipLevel = 0,
                LevelCount = 1,
                BaseArrayLayer = 0,
                LayerCount = 1
            }
        };
        ImageView depthView;
        Ensure(_vk.CreateImageView(_device, &viewInfo, null, &depthView), "create depth image view");
        _depthView = depthView;
    }

    private Format FindDepthFormat()
    {
        Format[] candidates = [Format.D32Sfloat, Format.D32SfloatS8Uint, Format.D24UnormS8Uint];
        foreach (Format candidate in candidates)
        {
            FormatProperties properties = _vk.GetPhysicalDeviceFormatProperties(_physicalDevice, candidate);
            if ((properties.OptimalTilingFeatures & FormatFeatureFlags.DepthStencilAttachmentBit) != 0)
            {
                return candidate;
            }
        }

        throw new NotSupportedException("The selected Vulkan device has no supported depth attachment format.");
    }

    private void CreateRenderPass()
    {
        AttachmentDescription* attachments = stackalloc AttachmentDescription[2];
        attachments[0] = new AttachmentDescription
        {
            Format = _swapchainFormat,
            Samples = SampleCountFlags.Count1Bit,
            LoadOp = AttachmentLoadOp.Clear,
            StoreOp = AttachmentStoreOp.Store,
            StencilLoadOp = AttachmentLoadOp.DontCare,
            StencilStoreOp = AttachmentStoreOp.DontCare,
            InitialLayout = ImageLayout.Undefined,
            FinalLayout = ImageLayout.PresentSrcKhr
        };
        attachments[1] = new AttachmentDescription
        {
            Format = _depthFormat,
            Samples = SampleCountFlags.Count1Bit,
            LoadOp = AttachmentLoadOp.Clear,
            StoreOp = AttachmentStoreOp.DontCare,
            StencilLoadOp = AttachmentLoadOp.DontCare,
            StencilStoreOp = AttachmentStoreOp.DontCare,
            InitialLayout = ImageLayout.Undefined,
            FinalLayout = ImageLayout.DepthStencilAttachmentOptimal
        };
        AttachmentReference colorReference = new() { Attachment = 0, Layout = ImageLayout.ColorAttachmentOptimal };
        AttachmentReference depthReference = new() { Attachment = 1, Layout = ImageLayout.DepthStencilAttachmentOptimal };
        SubpassDescription subpass = new()
        {
            PipelineBindPoint = PipelineBindPoint.Graphics,
            ColorAttachmentCount = 1,
            PColorAttachments = &colorReference,
            PDepthStencilAttachment = &depthReference
        };
        SubpassDependency dependency = new()
        {
            SrcSubpass = Vk.SubpassExternal,
            DstSubpass = 0,
            SrcStageMask = PipelineStageFlags.ColorAttachmentOutputBit,
            DstStageMask = PipelineStageFlags.ColorAttachmentOutputBit | PipelineStageFlags.EarlyFragmentTestsBit,
            DstAccessMask = AccessFlags.ColorAttachmentReadBit |
                            AccessFlags.ColorAttachmentWriteBit |
                            AccessFlags.DepthStencilAttachmentWriteBit
        };
        RenderPassCreateInfo createInfo = new()
        {
            SType = StructureType.RenderPassCreateInfo,
            AttachmentCount = 2,
            PAttachments = attachments,
            SubpassCount = 1,
            PSubpasses = &subpass,
            DependencyCount = 1,
            PDependencies = &dependency
        };

        RenderPass createdRenderPass;
        Ensure(_vk.CreateRenderPass(_device, &createInfo, null, &createdRenderPass), "create render pass");
        _renderPass = createdRenderPass;
    }

    private void CreateGraphicsPipeline()
    {
        string shaderDirectory = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shaders");
        byte[] vertexShaderBytes = File.ReadAllBytes(Path.Combine(shaderDirectory, "voxel.vert.spv"));
        byte[] fragmentShaderBytes = File.ReadAllBytes(Path.Combine(shaderDirectory, "voxel.frag.spv"));
        ShaderModule vertexShader = CreateShaderModule(vertexShaderBytes);
        ShaderModule fragmentShader = CreateShaderModule(fragmentShaderBytes);

        byte* entryPoint = stackalloc byte[5] { (byte)'m', (byte)'a', (byte)'i', (byte)'n', 0 };
        PipelineShaderStageCreateInfo* stages = stackalloc PipelineShaderStageCreateInfo[2];
        stages[0] = new PipelineShaderStageCreateInfo
        {
            SType = StructureType.PipelineShaderStageCreateInfo,
            Stage = ShaderStageFlags.VertexBit,
            Module = vertexShader,
            PName = entryPoint
        };
        stages[1] = new PipelineShaderStageCreateInfo
        {
            SType = StructureType.PipelineShaderStageCreateInfo,
            Stage = ShaderStageFlags.FragmentBit,
            Module = fragmentShader,
            PName = entryPoint
        };

        VertexInputBindingDescription binding = new()
        {
            Binding = 0,
            Stride = (uint)sizeof(GpuVertex),
            InputRate = VertexInputRate.Vertex
        };
        VertexInputAttributeDescription* attributes = stackalloc VertexInputAttributeDescription[4];
        attributes[0] = new VertexInputAttributeDescription
        {
            Location = 0,
            Binding = 0,
            Format = Format.R32G32B32Sfloat,
            Offset = 0
        };
        attributes[1] = new VertexInputAttributeDescription
        {
            Location = 1,
            Binding = 0,
            Format = Format.R32G32B32Sfloat,
            Offset = (uint)sizeof(Vector3)
        };
        attributes[2] = new VertexInputAttributeDescription
        {
            Location = 2, Binding = 0,
            Format = Format.R32Sfloat,
            Offset = 6 * sizeof(float)
        };
        attributes[3] = new VertexInputAttributeDescription
        {
            Location = 3, Binding = 0,
            Format = Format.R32G32Sfloat,
            Offset = 7 * sizeof(float)
        };
        PipelineVertexInputStateCreateInfo vertexInput = new()
        {
            SType = StructureType.PipelineVertexInputStateCreateInfo,
            VertexBindingDescriptionCount = 1,
            PVertexBindingDescriptions = &binding,
            VertexAttributeDescriptionCount = 4,
            PVertexAttributeDescriptions = attributes
        };
        PipelineInputAssemblyStateCreateInfo inputAssembly = new()
        {
            SType = StructureType.PipelineInputAssemblyStateCreateInfo,
            Topology = PrimitiveTopology.TriangleList
        };
        Viewport viewport = new()
        {
            X = 0,
            Y = 0,
            Width = _swapchainExtent.Width,
            Height = _swapchainExtent.Height,
            MinDepth = 0,
            MaxDepth = 1
        };
        Rect2D scissor = new() { Offset = default, Extent = _swapchainExtent };
        PipelineViewportStateCreateInfo viewportState = new()
        {
            SType = StructureType.PipelineViewportStateCreateInfo,
            ViewportCount = 1,
            PViewports = &viewport,
            ScissorCount = 1,
            PScissors = &scissor
        };
        PipelineRasterizationStateCreateInfo rasterizer = new()
        {
            SType = StructureType.PipelineRasterizationStateCreateInfo,
            PolygonMode = PolygonMode.Fill,
            CullMode = CullModeFlags.None,
            FrontFace = FrontFace.CounterClockwise,
            LineWidth = 1f
        };
        PipelineMultisampleStateCreateInfo multisampling = new()
        {
            SType = StructureType.PipelineMultisampleStateCreateInfo,
            RasterizationSamples = SampleCountFlags.Count1Bit
        };
        PipelineDepthStencilStateCreateInfo depthStencil = new()
        {
            SType = StructureType.PipelineDepthStencilStateCreateInfo,
            DepthTestEnable = Vk.True,
            DepthWriteEnable = Vk.True,
            DepthCompareOp = CompareOp.Less
        };
        PipelineColorBlendAttachmentState blendAttachment = new()
        {
            ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit |
                            ColorComponentFlags.BBit | ColorComponentFlags.ABit
        };
        PipelineColorBlendStateCreateInfo colorBlending = new()
        {
            SType = StructureType.PipelineColorBlendStateCreateInfo,
            AttachmentCount = 1,
            PAttachments = &blendAttachment
        };
        PushConstantRange cameraRange = new()
        {
            StageFlags = ShaderStageFlags.VertexBit,
            Offset = 0,
            Size = (uint)sizeof(CameraData)
        };
        PipelineLayoutCreateInfo layoutInfo = new()
        {
            SType = StructureType.PipelineLayoutCreateInfo,
            PushConstantRangeCount = 1,
            PPushConstantRanges = &cameraRange
        };
        PipelineLayout createdLayout;
        Ensure(_vk.CreatePipelineLayout(_device, &layoutInfo, null, &createdLayout), "create pipeline layout");
        _pipelineLayout = createdLayout;

        GraphicsPipelineCreateInfo pipelineInfo = new()
        {
            SType = StructureType.GraphicsPipelineCreateInfo,
            StageCount = 2,
            PStages = stages,
            PVertexInputState = &vertexInput,
            PInputAssemblyState = &inputAssembly,
            PViewportState = &viewportState,
            PRasterizationState = &rasterizer,
            PMultisampleState = &multisampling,
            PDepthStencilState = &depthStencil,
            PColorBlendState = &colorBlending,
            Layout = _pipelineLayout,
            RenderPass = _renderPass,
            Subpass = 0,
            BasePipelineIndex = -1
        };

        Pipeline createdPipeline;
        try
        {
            Ensure(_vk.CreateGraphicsPipelines(_device, default, 1, &pipelineInfo, null, &createdPipeline), "create graphics pipeline");
            _graphicsPipeline = createdPipeline;
        }
        finally
        {
            _vk.DestroyShaderModule(_device, fragmentShader, null);
            _vk.DestroyShaderModule(_device, vertexShader, null);
        }
    }

    private ShaderModule CreateShaderModule(byte[] code)
    {
        if (code.Length == 0 || code.Length % sizeof(uint) != 0)
        {
            throw new InvalidDataException("A Vulkan shader module must contain aligned SPIR-V words.");
        }

        ShaderModuleCreateInfo createInfo = new()
        {
            SType = StructureType.ShaderModuleCreateInfo,
            CodeSize = (nuint)code.Length
        };
        fixed (byte* codePointer = code)
        {
            createInfo.PCode = (uint*)codePointer;
            ShaderModule shaderModule;
            Ensure(_vk.CreateShaderModule(_device, &createInfo, null, &shaderModule), "create shader module");
            return shaderModule;
        }
    }

    private void Upload(ChunkBuffer mesh, GpuVertex[] vertices, uint[]? indices=null)
    {
        ulong bytes=(ulong)vertices.Length*(ulong)sizeof(GpuVertex)+(ulong)(indices?.Length ?? 0)*4;
        ulong bufferSize=indices==null ? bytes : (bytes+bytes/8+255)&~255UL;
        mesh.Capacity=bufferSize;
        BufferCreateInfo bufferInfo = new()
        {
            SType = StructureType.BufferCreateInfo,
            Size = bufferSize,
            Usage = BufferUsageFlags.VertexBufferBit | BufferUsageFlags.IndexBufferBit,
            SharingMode = SharingMode.Exclusive
        };
        VulkanBuffer createdBuffer;
        Ensure(_vk.CreateBuffer(_device, &bufferInfo, null, &createdBuffer), "create vertex buffer");
        mesh.Buffer = createdBuffer;

        _vk.GetBufferMemoryRequirements(_device, mesh.Buffer, out MemoryRequirements requirements);
        PhysicalDeviceMemoryProperties memoryProperties = _vk.GetPhysicalDeviceMemoryProperties(_physicalDevice);
        uint memoryTypeIndex = FindMemoryType(
            requirements.MemoryTypeBits,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit,
            memoryProperties);
        MemoryAllocateInfo allocationInfo = new()
        {
            SType = StructureType.MemoryAllocateInfo,
            AllocationSize = requirements.Size,
            MemoryTypeIndex = memoryTypeIndex
        };
        DeviceMemory createdMemory;
        Ensure(_vk.AllocateMemory(_device, &allocationInfo, null, &createdMemory), "allocate vertex memory");
        mesh.Memory = createdMemory;
        Ensure(_vk.BindBufferMemory(_device, mesh.Buffer, mesh.Memory, 0), "bind vertex memory");

        CopyMesh(mesh,vertices,indices);
    }

    private void CopyMesh(ChunkBuffer mesh,GpuVertex[] vertices,uint[]? indices)
    {
        ulong vb=(ulong)vertices.Length*(ulong)sizeof(GpuVertex);
        ulong ib=(ulong)(indices?.Length ?? 0)*4;
        if (vb+ib>mesh.Capacity) throw new InvalidOperationException("Mesh capacity exceeded.");
        void* target;
        Ensure(_vk.MapMemory(_device,mesh.Memory,0,vb+ib,default,&target),"map mesh");
        try
        {
            fixed (GpuVertex* source=vertices)
                System.Buffer.MemoryCopy(source,target,vb,vb);
            if (ib>0)
            {
                fixed (uint* source=indices)
                    System.Buffer.MemoryCopy(source,(byte*)target+vb,ib,ib);
            }
            mesh.IndexOffset=vb;
        }
        finally { _vk.UnmapMemory(_device,mesh.Memory); }
    }

    private void CreateCrosshairPipeline()
    {
        string shaderDirectory = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shaders");
        byte[] vertexShaderBytes = File.ReadAllBytes(Path.Combine(shaderDirectory, "crosshair.vert.spv"));
        byte[] fragmentShaderBytes = File.ReadAllBytes(Path.Combine(shaderDirectory, "overlay.frag.spv"));
        ShaderModule vertexShader = CreateShaderModule(vertexShaderBytes);
        ShaderModule fragmentShader = CreateShaderModule(fragmentShaderBytes);

        byte* entryPoint = stackalloc byte[5] { (byte)'m', (byte)'a', (byte)'i', (byte)'n', 0 };
        PipelineShaderStageCreateInfo* stages = stackalloc PipelineShaderStageCreateInfo[2];
        stages[0] = new PipelineShaderStageCreateInfo
        {
            SType = StructureType.PipelineShaderStageCreateInfo,
            Stage = ShaderStageFlags.VertexBit,
            Module = vertexShader,
            PName = entryPoint
        };
        stages[1] = new PipelineShaderStageCreateInfo
        {
            SType = StructureType.PipelineShaderStageCreateInfo,
            Stage = ShaderStageFlags.FragmentBit,
            Module = fragmentShader,
            PName = entryPoint
        };

        VertexInputBindingDescription binding = new()
        {
            Binding = 0,
            Stride = (uint)sizeof(OverlayVertex),
            InputRate = VertexInputRate.Vertex
        };
        VertexInputAttributeDescription* attributes = stackalloc VertexInputAttributeDescription[3];
        attributes[0] = new VertexInputAttributeDescription
        {
            Location = 0,
            Binding = 0,
            Format = Format.R32G32Sfloat,
            Offset = 0
        };
        attributes[1] = new VertexInputAttributeDescription
        {
            Location = 1,
            Binding = 0,
            Format = Format.R32G32B32Sfloat,
            Offset = (uint)sizeof(Vector2)
        };
        attributes[2] = new VertexInputAttributeDescription
        {
            Location = 2, Binding = 0,
            Format = Format.R32G32B32A32Sfloat,
            Offset = 5 * sizeof(float)
        };
        PipelineVertexInputStateCreateInfo vertexInput = new()
        {
            SType = StructureType.PipelineVertexInputStateCreateInfo,
            VertexBindingDescriptionCount = 1,
            PVertexBindingDescriptions = &binding,
            VertexAttributeDescriptionCount = 3,
            PVertexAttributeDescriptions = attributes
        };
        PipelineInputAssemblyStateCreateInfo inputAssembly = new()
        {
            SType = StructureType.PipelineInputAssemblyStateCreateInfo,
            Topology = PrimitiveTopology.TriangleList
        };
        Viewport viewport = new()
        {
            X = 0,
            Y = 0,
            Width = _swapchainExtent.Width,
            Height = _swapchainExtent.Height,
            MinDepth = 0,
            MaxDepth = 1
        };
        Rect2D scissor = new() { Offset = default, Extent = _swapchainExtent };
        PipelineViewportStateCreateInfo viewportState = new()
        {
            SType = StructureType.PipelineViewportStateCreateInfo,
            ViewportCount = 1,
            PViewports = &viewport,
            ScissorCount = 1,
            PScissors = &scissor
        };
        PipelineRasterizationStateCreateInfo rasterizer = new()
        {
            SType = StructureType.PipelineRasterizationStateCreateInfo,
            PolygonMode = PolygonMode.Fill,
            CullMode = CullModeFlags.None,
            FrontFace = FrontFace.CounterClockwise,
            LineWidth = 1f
        };
        PipelineMultisampleStateCreateInfo multisampling = new()
        {
            SType = StructureType.PipelineMultisampleStateCreateInfo,
            RasterizationSamples = SampleCountFlags.Count1Bit
        };
        PipelineDepthStencilStateCreateInfo depthStencil = new()
        {
            DepthTestEnable = Vk.False,
            DepthWriteEnable = Vk.False,
            DepthCompareOp = CompareOp.Always
        };
        PipelineColorBlendAttachmentState blendAttachment = new()
        {
            BlendEnable = Vk.True,
            SrcColorBlendFactor = BlendFactor.SrcAlpha,
            DstColorBlendFactor = BlendFactor.OneMinusSrcAlpha,
            ColorBlendOp = BlendOp.Add,
            SrcAlphaBlendFactor = BlendFactor.One,
            DstAlphaBlendFactor = BlendFactor.OneMinusSrcAlpha,
            AlphaBlendOp = BlendOp.Add,
            ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit |
                            ColorComponentFlags.BBit | ColorComponentFlags.ABit
        };
        PipelineColorBlendStateCreateInfo colorBlending = new()
        {
            SType = StructureType.PipelineColorBlendStateCreateInfo,
            AttachmentCount = 1,
            PAttachments = &blendAttachment
        };

        GraphicsPipelineCreateInfo pipelineInfo = new()
        {
            SType = StructureType.GraphicsPipelineCreateInfo,
            StageCount = 2,
            PStages = stages,
            PVertexInputState = &vertexInput,
            PInputAssemblyState = &inputAssembly,
            PViewportState = &viewportState,
            PRasterizationState = &rasterizer,
            PMultisampleState = &multisampling,
            PDepthStencilState = &depthStencil,
            PColorBlendState = &colorBlending,
            Layout = _pipelineLayout,
            RenderPass = _renderPass,
            Subpass = 0,
            BasePipelineIndex = -1
        };

        Pipeline createdPipeline;
        try
        {
            Ensure(_vk.CreateGraphicsPipelines(_device, default, 1, &pipelineInfo, null, &createdPipeline), "create crosshair pipeline");
            _crosshairPipeline = createdPipeline;
        }
        finally
        {
            _vk.DestroyShaderModule(_device, fragmentShader, null);
            _vk.DestroyShaderModule(_device, vertexShader, null);
        }
    }

    private void CreateCrosshairVertexBuffer()
    {
        BufferCreateInfo bufferInfo = new()
        {
            SType = StructureType.BufferCreateInfo,
            Size = (ulong)(HudCapacity * sizeof(OverlayVertex)),
            Usage = BufferUsageFlags.VertexBufferBit,
            SharingMode = SharingMode.Exclusive
        };
        VulkanBuffer createdBuffer;
        Ensure(_vk.CreateBuffer(_device, &bufferInfo, null, &createdBuffer), "create overlay vertex buffer");
        _overlayVertexBuffer = createdBuffer;

        _vk.GetBufferMemoryRequirements(_device, _overlayVertexBuffer, out MemoryRequirements requirements);
        PhysicalDeviceMemoryProperties memoryProperties = _vk.GetPhysicalDeviceMemoryProperties(_physicalDevice);
        uint memoryTypeIndex = FindMemoryType(
            requirements.MemoryTypeBits,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit,
            memoryProperties);
        MemoryAllocateInfo allocationInfo = new()
        {
            SType = StructureType.MemoryAllocateInfo,
            AllocationSize = requirements.Size,
            MemoryTypeIndex = memoryTypeIndex
        };
        DeviceMemory createdMemory;
        Ensure(_vk.AllocateMemory(_device, &allocationInfo, null, &createdMemory), "allocate overlay vertex memory");
        _overlayVertexMemory = createdMemory;
        Ensure(_vk.BindBufferMemory(_device, _overlayVertexBuffer, _overlayVertexMemory, 0), "bind overlay vertex memory");
    }

    // Coalesce cursor motion into one upload per frame, after the previous draw's fence.
    private void UpdateOverlayVertices() => _overlayDirty = true;

    private void UploadHud()
    {
        BuildHud();
        _overlayDirty = false;
        if (_overlayVertices.Count == 0) return;
        ulong bufferSize = (ulong)(_overlayVertices.Count * sizeof(OverlayVertex));
        void* mappedMemory = null;
        Ensure(_vk.MapMemory(_device, _overlayVertexMemory, 0, bufferSize, default, &mappedMemory), "map overlay vertex memory");
        try
        {
            fixed (OverlayVertex* vertexPointer = CollectionsMarshal.AsSpan(_overlayVertices))
            {
                System.Buffer.MemoryCopy(vertexPointer, mappedMemory, (long)bufferSize, (long)bufferSize);
            }
        }
        finally
        {
            _vk.UnmapMemory(_device, _overlayVertexMemory);
        }
    }

    private uint FindMemoryType(uint allowedTypes, MemoryPropertyFlags requested, PhysicalDeviceMemoryProperties properties)
    {
        for (uint index = 0; index < properties.MemoryTypeCount; index++)
        {
            bool typeAllowed = (allowedTypes & (1u << (int)index)) != 0;
            MemoryType type = properties.MemoryTypes[(int)index];
            if (typeAllowed && (type.PropertyFlags & requested) == requested)
            {
                return index;
            }
        }

        throw new NotSupportedException("The Vulkan device has no host-visible coherent memory for the voxel mesh.");
    }

    private void CreateFramebuffers()
    {
        _framebuffers = new Framebuffer[_imageViews.Length];
        ImageView* attachments = stackalloc ImageView[2];
        attachments[1] = _depthView;
        for (int index = 0; index < _imageViews.Length; index++)
        {
            attachments[0] = _imageViews[index];
            FramebufferCreateInfo createInfo = new()
            {
                SType = StructureType.FramebufferCreateInfo,
                RenderPass = _renderPass,
                AttachmentCount = 2,
                PAttachments = attachments,
                Width = _swapchainExtent.Width,
                Height = _swapchainExtent.Height,
                Layers = 1
            };
            Framebuffer framebuffer;
            Ensure(_vk.CreateFramebuffer(_device, &createInfo, null, &framebuffer), "create framebuffer");
            _framebuffers[index] = framebuffer;
        }
    }

    private void CreateCommandPool()
    {
        CommandPoolCreateInfo createInfo = new()
        {
            SType = StructureType.CommandPoolCreateInfo,
            Flags = CommandPoolCreateFlags.ResetCommandBufferBit,
            QueueFamilyIndex = _queueFamilies.Graphics
        };
        CommandPool commandPool;
        Ensure(_vk.CreateCommandPool(_device, &createInfo, null, &commandPool), "create command pool");
        _commandPool = commandPool;
    }

    private void CreateCommandBuffers()
    {
        _commandBuffers = new CommandBuffer[_framebuffers.Length];
        CommandBufferAllocateInfo allocateInfo = new()
        {
            SType = StructureType.CommandBufferAllocateInfo,
            CommandPool = _commandPool,
            Level = CommandBufferLevel.Primary,
            CommandBufferCount = (uint)_commandBuffers.Length
        };
        fixed (CommandBuffer* commandBufferPointer = _commandBuffers)
        {
            Ensure(_vk.AllocateCommandBuffers(_device, &allocateInfo, commandBufferPointer), "allocate command buffers");
        }

    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CameraData
    {
        public Matrix4x4 ViewProjection;
        public Vector4 Eye;
        public Vector4 Target;
        public Vector4 Sun;
        public Vector4 Look;
    }

    private void RecordCommandBuffer(CommandBuffer commandBuffer, int imageIndex, Matrix4x4 viewProjection)
    {
        ClearValue* clearValues = stackalloc ClearValue[2];
        clearValues[0] = new ClearValue
        {
            Color = new ClearColorValue
            {
                Float32_0 = 0.48f,
                Float32_1 = 0.70f,
                Float32_2 = 0.90f,
                Float32_3 = 1f
            }
        };
        clearValues[1] = new ClearValue
        {
            DepthStencil = new ClearDepthStencilValue { Depth = 1f, Stencil = 0 }
        };

        CommandBufferBeginInfo beginInfo = new() { SType = StructureType.CommandBufferBeginInfo };
        Ensure(_vk.BeginCommandBuffer(commandBuffer, &beginInfo), "begin command buffer");

        RenderPassBeginInfo renderPassInfo = new()
        {
            SType = StructureType.RenderPassBeginInfo,
            RenderPass = _renderPass,
            Framebuffer = _framebuffers[imageIndex],
            RenderArea = new Rect2D { Offset = default, Extent = _swapchainExtent },
            ClearValueCount = 2,
            PClearValues = clearValues
        };

        _vk.CmdBeginRenderPass(commandBuffer, &renderPassInfo, SubpassContents.Inline);
        _vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, _graphicsPipeline);
        ulong offset = 0;
        float angle = _world.Clock.SunAngle;
        float altitude = MathF.Sin(angle);
        bool heldLight = SelectedBlock == BlockType.Lantern && _world.Inventory.SelectedCount > 0;
        CameraData camera = new()
        {
            ViewProjection = CreateViewProjectionMatrix(true),
            Target = new Vector4(0,0,0,-SceneChunkRadius*16),
            Eye = new Vector4(_cameraPosition, heldLight ? 1 : 0),
            Sun = new Vector4(MathF.Cos(angle), .96f * altitude, .28f * altitude,
                (float)(_world.Clock.Phase * WorldClock.SecondsPerDay)),
            Look = new Vector4(GetForwardDirection(), (float)_swapchainExtent.Width / _swapchainExtent.Height)
        };
        if (!_hideHud && _cursorCaptured && TryRaycast(6f, out BlockHit hit))
            camera.Target = new Vector4(hit.X, hit.Y, hit.Z, SceneChunkRadius*16);
        _vk.CmdPushConstants(commandBuffer, _pipelineLayout, ShaderStageFlags.VertexBit, 0, (uint)sizeof(CameraData), &camera);
        _drawnChunks=0;
        foreach (var (position,mesh) in _meshes)
        {
            if (mesh.Count == 0 || !ChunkVisibility.Visible(position,mesh.Top,viewProjection)) continue;
            _drawnChunks++;
            VulkanBuffer buffer = mesh.Buffer;
            _vk.CmdBindVertexBuffers(commandBuffer, 0, 1, &buffer, &offset);
            _vk.CmdBindIndexBuffer(commandBuffer,buffer,mesh.IndexOffset,IndexType.Uint32);
            _vk.CmdDrawIndexed(commandBuffer,mesh.Count,1,0,0,0);
        }
        if (_itemMesh.Count > 0)
        {
            VulkanBuffer items = _itemMesh.Buffer;
            _vk.CmdBindVertexBuffers(commandBuffer,0,1,&items,&offset);
            _vk.CmdDraw(commandBuffer,_itemMesh.Count,1,0,0);
        }
        VulkanBuffer sky = _skyTriangle.Buffer;
        _vk.CmdBindVertexBuffers(commandBuffer, 0, 1, &sky, &offset);
        _vk.CmdDraw(commandBuffer, 3, 1, 0, 0);
        _vk.CmdBindPipeline(commandBuffer, PipelineBindPoint.Graphics, _crosshairPipeline);
        VulkanBuffer overlayBuffer = _overlayVertexBuffer;
        _vk.CmdBindVertexBuffers(commandBuffer, 0, 1, &overlayBuffer, &offset);
        _vk.CmdDraw(commandBuffer, (uint)_overlayVertices.Count, 1, 0, 0);
        _vk.CmdEndRenderPass(commandBuffer);
        Ensure(_vk.EndCommandBuffer(commandBuffer), "end command buffer");
    }

    private void CreateSynchronizationObjects()
    {
        SemaphoreCreateInfo semaphoreInfo = new() { SType = StructureType.SemaphoreCreateInfo };
        FenceCreateInfo fenceInfo = new()
        {
            SType = StructureType.FenceCreateInfo,
            Flags = FenceCreateFlags.SignaledBit
        };
        VulkanSemaphore imageAvailable;
        VulkanSemaphore renderFinished;
        Fence frameFence;
        Ensure(_vk.CreateSemaphore(_device, &semaphoreInfo, null, &imageAvailable), "create image-available semaphore");
        _imageAvailable = imageAvailable;
        Ensure(_vk.CreateSemaphore(_device, &semaphoreInfo, null, &renderFinished), "create render-finished semaphore");
        _renderFinished = renderFinished;
        Ensure(_vk.CreateFence(_device, &fenceInfo, null, &frameFence), "create frame fence");
        _frameFence = frameFence;
    }

    private Matrix4x4 CreateViewProjectionMatrix(bool relative=false)
    {
        Vector3 direction = GetForwardDirection();
        Matrix4x4 view = Matrix4x4.CreateLookAt(Vector3.Zero,direction,Vector3.UnitY);
        if (!relative) view=Matrix4x4.CreateTranslation(-_cameraPosition)*view;
        float aspect = (float)_swapchainExtent.Width / _swapchainExtent.Height;
        Matrix4x4 projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, aspect, 0.1f, 512f);
        projection.M22 *= -1f;
        return view * projection;
    }

    private Vector3 GetForwardDirection()
    {
        float cosPitch = MathF.Cos(_cameraPitch);
        return new Vector3(
            cosPitch * MathF.Cos(_cameraYaw),
            MathF.Sin(_cameraPitch),
            cosPitch * MathF.Sin(_cameraYaw));
    }

    private void OnMouseMove(IMouse mouse, Vector2 position)
    {
        _ = mouse;
        if (_packOpen)
        {
            TrackPackPointer(position);
            return;
        }
        if (!_cursorCaptured || _consoleOpen || _guide)
        {
            return;
        }

        if (!_hasMousePosition)
        {
            _lastMousePosition = position;
            _hasMousePosition = true;
            return;
        }

        Vector2 delta = position - _lastMousePosition;
        _lastMousePosition = position;
        _cameraYaw += delta.X * 0.0025f;
        _cameraPitch = Math.Clamp(_cameraPitch - delta.Y * 0.0025f, -1.54f, 1.54f);
    }

    private void HandlePendingBlockAction()
    {
        if (!_pendingBreak && !_pendingPlace)
        {
            return;
        }

        bool breakBlock = _pendingBreak;
        bool placeBlock = _pendingPlace;
        _pendingBreak = false;
        _pendingPlace = false;

        if (!TryRaycast(6f, out BlockHit hit))
        {
            return;
        }

        if (_world.Connection is { } peer)
        {
            if (breakBlock) peer.Request(new(hit.X,hit.Y,hit.Z,BlockType.Air));
            else if (SelectedBlock != BlockType.Air)
                peer.Request(new(hit.PlaceX,hit.PlaceY,hit.PlaceZ,SelectedBlock));
            return;
        }
        if (placeBlock && !ShiftDown && _world.Simulation.Toggle(new(hit.X,hit.Y,hit.Z)))
        {
            CancelActions();
            RefreshBlock(hit.X,hit.Z);
            _dirty=true;
            Chimes.Play("switch");
            Notify("SIGNAL CHANGED");
            return;
        }
        if (breakBlock)
        {
            BlockType target = _world.GetBlock(hit.X, hit.Y, hit.Z);
            BlockType drop = PlayerInventory.GetDrop(target);
            if (target == BlockType.Crate && _world.OpenCrate(new(hit.X,hit.Y,hit.Z)).Any(s=>!s.IsEmpty))
            {
                Notify("EMPTY STORAGE FIRST");
                return;
            }
            if (target is BlockType.Bedrock or BlockType.Flow)
            {
                return;
            }

            if (!_world.Simulation.State.Creative && drop != BlockType.Air && !_world.Inventory.CanAdd(drop))
            {
                Notify("BACKPACK FULL");
                return;
            }

            if (target != BlockType.Air && _world.SetBlock(hit.X, hit.Y, hit.Z, BlockType.Air))
            {
                if (_echo == new BlockPosition(hit.X, hit.Y, hit.Z)) _echo = null;
                _lastBatch = null;
                if (drop != BlockType.Air && !_world.Simulation.State.Creative)
                {
                    _world.Inventory.TryAdd(drop);
                    Console.WriteLine($"Collected {BlockCatalog.Get(drop).Name} x1 ({_world.Inventory.GetCount(drop)} total).");
                }

                Console.WriteLine($"Broke {BlockCatalog.Get(target).Name} at ({hit.X}, {hit.Y}, {hit.Z}).");
                _dirty = true;
                Chimes.Play("collect");
                Notify(_world.Simulation.State.Creative ? "REMOVED" : $"+1 {drop}");
                RefreshBlock(hit.X, hit.Z);
            }

            return;
        }

        if (placeBlock && !ShiftDown && _world.GetBlock(hit.X,hit.Y,hit.Z)==BlockType.Crate)
        {
            OpenStorage(hit);
            return;
        }
        if (placeBlock && _buildMode != 0)
        {
            CancelActions();
            BuildBatch(hit);
            return;
        }
        if (placeBlock && _world.Inventory.SelectedCount == 0)
        {
            Notify("EMPTY SLOT / E BACKPACK");
            return;
        }

        BlockType placed = SelectedBlock;
        if (placed == BlockType.Nursery && (!_world.HasSoil(new(hit.PlaceX,hit.PlaceY,hit.PlaceZ)) ||
            hit.PlaceY + 6 >= VoxelChunk.Height))
        { Notify("NEED SOIL AND HEIGHT"); return; }
        if (placeBlock && IsInsideRenderedArea(hit.PlaceX, hit.PlaceZ) &&
            _world.GetBlock(hit.PlaceX, hit.PlaceY, hit.PlaceZ) == BlockType.Air &&
            !WouldIntersectPlayer(hit.PlaceX, hit.PlaceY, hit.PlaceZ) &&
            _world.SetBlock(hit.PlaceX, hit.PlaceY, hit.PlaceZ, placed))
        {
            Chimes.Play("build");
            if (!_world.Simulation.State.Creative) _world.Inventory.TryConsumeSelected();
            _lastBatch = null;
            Console.WriteLine($"Placed {BlockCatalog.Get(placed).Name} at ({hit.PlaceX}, {hit.PlaceY}, {hit.PlaceZ}); {_world.Inventory.SelectedCount} left.");
            _dirty = true;
            Notify(placed == BlockType.Lantern ? "R SET HOME / T REST" :
                placed == BlockType.Nursery ? "P HARVEST / SHIFT P AUTO" : null);
            RefreshBlock(hit.PlaceX, hit.PlaceZ);
        }
    }

    private bool TryRaycast(float reach, out BlockHit hit)
    {
        Vector3 direction = GetForwardDirection();
        int x = (int)MathF.Floor(_cameraPosition.X);
        int y = (int)MathF.Floor(_cameraPosition.Y);
        int z = (int)MathF.Floor(_cameraPosition.Z);
        int previousX = x;
        int previousY = y;
        int previousZ = z;
        int stepX = Math.Sign(direction.X);
        int stepY = Math.Sign(direction.Y);
        int stepZ = Math.Sign(direction.Z);
        float deltaX = stepX == 0 ? float.PositiveInfinity : MathF.Abs(1f / direction.X);
        float deltaY = stepY == 0 ? float.PositiveInfinity : MathF.Abs(1f / direction.Y);
        float deltaZ = stepZ == 0 ? float.PositiveInfinity : MathF.Abs(1f / direction.Z);
        float maxX = stepX > 0 ? (x + 1f - _cameraPosition.X) / direction.X :
            stepX < 0 ? (_cameraPosition.X - x) / -direction.X : float.PositiveInfinity;
        float maxY = stepY > 0 ? (y + 1f - _cameraPosition.Y) / direction.Y :
            stepY < 0 ? (_cameraPosition.Y - y) / -direction.Y : float.PositiveInfinity;
        float maxZ = stepZ > 0 ? (z + 1f - _cameraPosition.Z) / direction.Z :
            stepZ < 0 ? (_cameraPosition.Z - z) / -direction.Z : float.PositiveInfinity;
        float distance = 0f;

        while (distance <= reach)
        {
            if (IsInsideRenderedArea(x, z))
            {
                BlockType block = _world.GetBlock(x, y, z);
                if (block != BlockType.Air)
                {
                    hit = new BlockHit(x, y, z, previousX, previousY, previousZ);
                    return true;
                }
            }

            previousX = x;
            previousY = y;
            previousZ = z;

            if (maxX <= maxY && maxX <= maxZ)
            {
                x += stepX;
                distance = maxX;
                maxX += deltaX;
            }
            else if (maxY <= maxZ)
            {
                y += stepY;
                distance = maxY;
                maxY += deltaY;
            }
            else
            {
                z += stepZ;
                distance = maxZ;
                maxZ += deltaZ;
            }
        }

        hit = default;
        return false;
    }

    private bool IsInsideRenderedArea(int worldX, int worldZ)
    {
        ChunkPosition position = ChunkPosition.FromWorld(worldX, worldZ);
        return Math.Abs(position.X - _renderedChunkCenter.X) <= SceneChunkRadius &&
               Math.Abs(position.Z - _renderedChunkCenter.Z) <= SceneChunkRadius;
    }

    private bool WouldIntersectPlayer(int x, int y, int z) =>
        _cameraPosition.X + PlayerMovement.Radius > x && _cameraPosition.X - PlayerMovement.Radius < x + 1 &&
        _cameraPosition.Y + PlayerMovement.HeadClearance > y && _cameraPosition.Y - PlayerMovement.EyeHeight < y + 1 &&
        _cameraPosition.Z + PlayerMovement.Radius > z && _cameraPosition.Z - PlayerMovement.Radius < z + 1;

    private int _staleShifts;
    private void UpdateChunkStreaming()
    {
        ChunkPosition cameraCenter = GetCameraChunkCenter();
        if (_shift is { IsCompleted:false }) return;
        if (_shift != null)
        {
            var ready=_shift.GetAwaiter().GetResult();
            _shift=null;
            if (cameraCenter!=_renderedChunkCenter && _world.AdoptArea(ready.Area,ready.Revision))
            {
                _staleShifts=0;
                _renderedChunkCenter=ready.Center;
                Prune(ready.Center,SceneChunkRadius);
                for(int i=0;i<ready.Pending.Count;i++)
                    ReplaceMesh(ready.Pending[i].Position,ready.Pending[i].Edges,ready.Output[i]);
                _world.UnloadChunksOutside(ready.Center,SceneChunkRadius+1);
            }
        }
        if (cameraCenter==_renderedChunkCenter) { _staleShifts=0; return; }
        if (++_staleShifts>3)
        {
            // Continuous edits must not keep a player outside the visible area.
            _staleShifts=0;
            _renderedChunkCenter=cameraCenter;
            StreamMeshes();
            _world.UnloadChunksOutside(cameraCenter,SceneChunkRadius+1);
        }
        else ScheduleShift(cameraCenter);
    }

    private ChunkPosition GetCameraChunkCenter() =>
        ChunkPosition.FromWorld((int)MathF.Floor(_cameraPosition.X), (int)MathF.Floor(_cameraPosition.Z));

    private readonly record struct BlockHit(int X, int Y, int Z, int PlaceX, int PlaceY, int PlaceZ);

    private void CaptureCursor()
    {
        _mouse.Cursor.CursorMode = _mouse.Cursor.IsSupported(CursorMode.Raw)
            ? CursorMode.Raw
            : CursorMode.Hidden;
        _cursorCaptured = true;
        _hasMousePosition = false;
    }

    private void ReleaseCursor()
    {
        if (!_cursorCaptured)
        {
            return;
        }

        _mouse.Cursor.CursorMode = CursorMode.Normal;
        _cursorCaptured = false;
        _hasMousePosition = false;
    }

    private void Ensure(Result result, string operation)
    {
        if (result != Result.Success)
        {
            throw new InvalidOperationException($"Vulkan could not {operation}: {result}.");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        RememberView();
        _disposed = true;
        _world.BlockChanged -= OnPluginWorldBlockChanged;
        _mouse.MouseMove -= OnMouseMove;
        _mouse.MouseDown -= OnMouseDown;
        _mouse.MouseUp -= OnMouseUp;
        _mouse.Scroll -= OnScroll;
        _keyboard.KeyDown -= OnKeyDown;
        _keyboard.KeyUp -= OnKeyUp;
        _window.FocusChanged -= OnFocusChanged;
        ReleaseCursor();
        if (_vk is null)
        {
            return;
        }

        if (_device.Handle != 0)
        {
            _vk.DeviceWaitIdle(_device);

            if (_frameFence.Handle != 0) _vk.DestroyFence(_device, _frameFence, null);
            if (_imageAvailable.Handle != 0) _vk.DestroySemaphore(_device, _imageAvailable, null);
            if (_renderFinished.Handle != 0) _vk.DestroySemaphore(_device, _renderFinished, null);

            foreach (Framebuffer framebuffer in _framebuffers)
            {
                if (framebuffer.Handle != 0) _vk.DestroyFramebuffer(_device, framebuffer, null);
            }

            if (_commandPool.Handle != 0) _vk.DestroyCommandPool(_device, _commandPool, null);
            if (_depthView.Handle != 0) _vk.DestroyImageView(_device, _depthView, null);
            if (_crosshairPipeline.Handle != 0) _vk.DestroyPipeline(_device, _crosshairPipeline, null);
            if (_graphicsPipeline.Handle != 0) _vk.DestroyPipeline(_device, _graphicsPipeline, null);
            if (_pipelineLayout.Handle != 0) _vk.DestroyPipelineLayout(_device, _pipelineLayout, null);
            if (_renderPass.Handle != 0) _vk.DestroyRenderPass(_device, _renderPass, null);

            foreach (ImageView imageView in _imageViews)
            {
                if (imageView.Handle != 0) _vk.DestroyImageView(_device, imageView, null);
            }

            if (_depthImage.Handle != 0) _vk.DestroyImage(_device, _depthImage, null);
            if (_depthMemory.Handle != 0) _vk.FreeMemory(_device, _depthMemory, null);
            if (_overlayVertexBuffer.Handle != 0) _vk.DestroyBuffer(_device, _overlayVertexBuffer, null);
            if (_overlayVertexMemory.Handle != 0) _vk.FreeMemory(_device, _overlayVertexMemory, null);
            foreach (ChunkBuffer mesh in _meshes.Values) FreeMesh(mesh);
            FreeMesh(_skyTriangle);
            FreeMesh(_itemMesh);

            if (_swapchain.Handle != 0) _swapchainApi.DestroySwapchain(_device, _swapchain, null);
            _vk.DestroyDevice(_device, null);
        }

        if (_surface.Handle != 0 && _instance.Handle != 0 && _surfaceApi is not null)
        {
            _surfaceApi.DestroySurface(_instance, _surface, null);
        }

        if (_instance.Handle != 0)
        {
            _vk.DestroyInstance(_instance, null);
        }

        _vk.Dispose();
    }

    private readonly record struct QueueFamilies(uint Graphics, uint Present);
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct GpuVertex
    {
        public readonly Vector3 Position;
        public readonly Vector3 Color;

        public readonly float Surface;
        public readonly Vector2 Light;

        public GpuVertex(Vector3 position, Vector3 color, float surface, Vector2 light)
        {
            Position = position;
            Color = color;
            Surface = surface;
            Light = light;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct OverlayVertex
    {
        public readonly Vector2 Position;
        public readonly Vector3 Color;

        public readonly Vector4 Detail;

        public OverlayVertex(Vector2 position, Vector3 color, Vector4 detail)
        {
            Position = position;
            Color = color;
            Detail = detail;
        }
    }
}
