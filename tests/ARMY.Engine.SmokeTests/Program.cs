using ARMY.Engine;

var checks = new List<(string Name, Action Run)>
{
    ("Inspect and bind a PE import table end-to-end", () =>
    {
        const ulong imageBase = 0x0000000140000000;
        var bytes = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x1100u).CopyTo(bytes, 0x110);
        BitConverter.GetBytes(40u).CopyTo(bytes, 0x114);
        BitConverter.GetBytes(0x1180u).CopyTo(bytes, 0x300);
        BitConverter.GetBytes(0x1140u).CopyTo(bytes, 0x30C);
        BitConverter.GetBytes(0x1160u).CopyTo(bytes, 0x310);
        BitConverter.GetBytes(0x1150u).CopyTo(bytes, 0x380);
        BitConverter.GetBytes(0x8000000000000007UL).CopyTo(bytes, 0x388);
        BitConverter.GetBytes(0UL).CopyTo(bytes, 0x390);
        System.Text.Encoding.ASCII.GetBytes("xboxkrnl.exe\0").CopyTo(bytes, 0x340);
        BitConverter.GetBytes((ushort)0).CopyTo(bytes, 0x350);
        System.Text.Encoding.ASCII.GetBytes("KeQueryPerformanceCounter\0").CopyTo(bytes, 0x352);

        var memory = new GuestAddressSpace();
        memory.Allocate(GuestAddressSpace.PageSize * 8,
            GuestMemoryAccess.Read | GuestMemoryAccess.Execute, "guest-kernel-services", 0x0000000200000000);
        var iat = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "mapped-image-data", imageBase + 0x1000);
        memory.Protect(iat, GuestAddressSpace.PageSize, GuestMemoryAccess.Read);
        var resolver = new GuestImportResolver();
        resolver.RegisterModule("xboxkrnl.exe", new[]
        {
            new GuestExport("KeQueryPerformanceCounter", 1, 0x0000000200001000),
            new GuestExport("OrdinalSeven", 7, 0x0000000200007000)
        });

        var result = new GuestPeImportBinder().InspectAndBind(bytes, memory, imageBase, resolver);
        Assert(result.Success && result.InspectedImportCount == 2 && result.BoundCount == 2,
            "The complete PE import inspection and binding pipeline should succeed.");
        Assert(memory.ReadUInt64(iat + 0x160) == 0x0000000200001000 &&
               memory.ReadUInt64(iat + 0x168) == 0x0000000200007000,
            "The integrated import pipeline wrote incorrect IAT targets.");
    }),

    ("Bind PE IAT slots only to registered ARMY guest services", () =>
    {
        const ulong imageBase = 0x0000000140000000;
        var memory = new GuestAddressSpace();
        memory.Allocate(GuestAddressSpace.PageSize * 3,
            GuestMemoryAccess.Read | GuestMemoryAccess.Execute, "guest-kernel-services", 0x0000000200000000);
        var iat = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-imports", imageBase + 0x1000);
        memory.WriteUInt64(iat, 0x1111);
        memory.WriteUInt64(iat + 8, 0x2222);
        memory.Protect(iat, GuestAddressSpace.PageSize, GuestMemoryAccess.Read);

        var resolver = new GuestImportResolver();
        resolver.RegisterModule("xboxkrnl.dll", new[]
        {
            new GuestExport("KeQueryPerformanceCounter", 1, 0x0000000200001000),
            new GuestExport("KeQuerySystemTime", 2, 0x0000000200002000)
        });
        var imports = new[]
        {
            new GuestPeImport("xboxkrnl.dll", "KeQueryPerformanceCounter", null, 0x1000),
            new GuestPeImport("xboxkrnl.dll", null, 2, 0x1008)
        };
        var result = new GuestPeImportBinder().Bind(memory, imageBase, imports, resolver);
        Assert(result.Success && result.BoundCount == 2,
            "Both registered guest imports should bind successfully.");
        Assert(memory.ReadUInt64(iat) == 0x0000000200001000 &&
               memory.ReadUInt64(iat + 8) == 0x0000000200002000,
            "The IAT slots contain incorrect guest export addresses.");
        Assert(!memory.IsAccessible(iat, 16, GuestMemoryAccess.Write),
            "The original read-only protection must be restored after binding.");
    }),
    ("Do not partially bind an IAT when a guest service is missing", () =>
    {
        const ulong imageBase = 0x0000000140000000;
        var memory = new GuestAddressSpace();
        memory.Allocate(GuestAddressSpace.PageSize * 2,
            GuestMemoryAccess.Read | GuestMemoryAccess.Execute, "guest-kernel-services", 0x0000000200000000);
        var iat = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-imports", imageBase + 0x1000);
        memory.WriteUInt64(iat, 0xABCD);
        memory.Protect(iat, GuestAddressSpace.PageSize, GuestMemoryAccess.Read);
        var resolver = new GuestImportResolver();
        resolver.RegisterModule("xboxkrnl.dll", new[]
        {
            new GuestExport("KeQueryPerformanceCounter", 1, 0x0000000200001000)
        });
        var imports = new[]
        {
            new GuestPeImport("xboxkrnl.dll", "KeQueryPerformanceCounter", null, 0x1000),
            new GuestPeImport("xboxkrnl.dll", "MissingService", null, 0x1008)
        };
        var result = new GuestPeImportBinder().Bind(memory, imageBase, imports, resolver);
        Assert(!result.Success && result.BoundCount == 0 && memory.ReadUInt64(iat) == 0xABCD,
            "An unresolved import must leave every IAT slot untouched.");
        Assert(!memory.IsAccessible(iat, 8, GuestMemoryAccess.Write),
            "A failed bind must preserve original guest memory protection.");
    }),

    ("Reject resolved guest imports that point outside guest memory", () =>
    {
        const ulong imageBase = 0x0000000140000000;
        var memory = new GuestAddressSpace();
        var iat = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-imports", imageBase + 0x1000);
        memory.WriteUInt64(iat, 0xABCD);
        memory.Protect(iat, GuestAddressSpace.PageSize, GuestMemoryAccess.Read);

        var resolver = new GuestImportResolver();
        resolver.RegisterModule("armygame.dll", new[]
        {
            new GuestExport("UnmappedService", 1, 0x00000000DEADBEEF)
        });
        var result = new GuestPeImportBinder().Bind(memory, imageBase,
            [new GuestPeImport("armygame.dll", "UnmappedService", null, 0x1000)], resolver);

        Assert(!result.Success && result.BoundCount == 0 && memory.ReadUInt64(iat) == 0xABCD,
            "An import resolved to an unmapped guest address must not be written into the IAT.");
        Assert(!memory.IsAccessible(iat, sizeof(ulong), GuestMemoryAccess.Write),
            "Rejecting an invalid target must preserve the IAT page protection.");
    }),
    ("Inspect AMD64 PE exports by name and ordinal without loading DLLs", () =>
    {
        var bytes = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x1000u).CopyTo(bytes, 0x108); // Export directory RVA.
        BitConverter.GetBytes(0x100u).CopyTo(bytes, 0x10C);
        BitConverter.GetBytes(1u).CopyTo(bytes, 0x210); // Ordinal base.
        BitConverter.GetBytes(2u).CopyTo(bytes, 0x214); // Number of functions.
        BitConverter.GetBytes(1u).CopyTo(bytes, 0x218); // Number of names.
        BitConverter.GetBytes(0x1040u).CopyTo(bytes, 0x21C); // Address table.
        BitConverter.GetBytes(0x1048u).CopyTo(bytes, 0x220); // Name pointer table.
        BitConverter.GetBytes(0x104Cu).CopyTo(bytes, 0x224); // Ordinal table.
        BitConverter.GetBytes(0x1100u).CopyTo(bytes, 0x240); // Function ordinal 1 outside the export directory.
        BitConverter.GetBytes(0x1070u).CopyTo(bytes, 0x244); // Forwarder ordinal 2.
        BitConverter.GetBytes(0x1050u).CopyTo(bytes, 0x248); // Name RVA.
        BitConverter.GetBytes((ushort)0).CopyTo(bytes, 0x24C); // Name -> function index 0.
        System.Text.Encoding.ASCII.GetBytes("ArmyInitialize\0").CopyTo(bytes, 0x250);
        System.Text.Encoding.ASCII.GetBytes("KERNEL32.Sleep\0").CopyTo(bytes, 0x270);

        var result = new GuestPeExportInspector().Inspect(bytes);
        Assert(result.Success && result.OrdinalBase == 1 && result.Exports.Count == 2,
            "The PE export directory should expose both function ordinals. Success=" + result.Success +
            ", count=" + result.Exports.Count + ", errors=" + string.Join(" | ", result.Errors));
        Assert(result.Exports[0].Name == "ArmyInitialize" &&
               result.Exports[0].Ordinal == 1 && result.Exports[0].FunctionRva == 0x1100,
            "The named PE export was parsed incorrectly.");
        Assert(result.Exports[1].Name == string.Empty &&
               result.Exports[1].Ordinal == 2 && result.Exports[1].IsForwarded,
            "The ordinal-only forwarded export should be identified without being resolved.");
    }),
    ("Reject malformed AMD64 PE export ordinal tables", () =>
    {
        var bytes = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x1000u).CopyTo(bytes, 0x108);
        BitConverter.GetBytes(0x80u).CopyTo(bytes, 0x10C);
        BitConverter.GetBytes(1u).CopyTo(bytes, 0x210);
        BitConverter.GetBytes(1u).CopyTo(bytes, 0x214);
        BitConverter.GetBytes(1u).CopyTo(bytes, 0x218);
        BitConverter.GetBytes(0x1040u).CopyTo(bytes, 0x21C);
        BitConverter.GetBytes(0x1048u).CopyTo(bytes, 0x220);
        BitConverter.GetBytes(0x104Cu).CopyTo(bytes, 0x224);
        BitConverter.GetBytes(0x1060u).CopyTo(bytes, 0x240);
        BitConverter.GetBytes(0x1050u).CopyTo(bytes, 0x248);
        BitConverter.GetBytes((ushort)4).CopyTo(bytes, 0x24C); // Out of range.
        System.Text.Encoding.ASCII.GetBytes("ArmyInitialize\0").CopyTo(bytes, 0x250);

        var result = new GuestPeExportInspector().Inspect(bytes);
        Assert(!result.Success && result.Exports.Count == 0,
            "An out-of-range export ordinal index must be rejected.");
    }),
    ("Register mapped PE exports for guest-to-guest imports", () =>
    {
        var bytes = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x1000u).CopyTo(bytes, 0x108);
        BitConverter.GetBytes(0x100u).CopyTo(bytes, 0x10C);
        BitConverter.GetBytes(1u).CopyTo(bytes, 0x210);
        BitConverter.GetBytes(2u).CopyTo(bytes, 0x214);
        BitConverter.GetBytes(1u).CopyTo(bytes, 0x218);
        BitConverter.GetBytes(0x1040u).CopyTo(bytes, 0x21C);
        BitConverter.GetBytes(0x1048u).CopyTo(bytes, 0x220);
        BitConverter.GetBytes(0x104Cu).CopyTo(bytes, 0x224);
        BitConverter.GetBytes(0x1100u).CopyTo(bytes, 0x240);
        BitConverter.GetBytes(0x1110u).CopyTo(bytes, 0x244); // Ordinal-only export.
        BitConverter.GetBytes(0x1050u).CopyTo(bytes, 0x248);
        BitConverter.GetBytes((ushort)0).CopyTo(bytes, 0x24C);
        System.Text.Encoding.ASCII.GetBytes("ArmyInitialize\0").CopyTo(bytes, 0x250);

        var memory = new GuestAddressSpace();
        var mapped = new GuestPeImageMapper().Map(bytes, memory);
        Assert(mapped.Success && mapped.Image is not null, "The synthetic guest PE should map.");
        var image = mapped.Image!;
        try
        {
            var inspected = new GuestPeExportInspector().Inspect(bytes);
            var resolver = new GuestImportResolver();
            var registered = new GuestPeExportRegistrar().Register(
                resolver, "armygame.dll", image, inspected);
            Assert(registered.Success && registered.RegisteredCount == 2,
                "The mapped PE export should register as a guest module. Inspection errors=" +
                string.Join(" | ", inspected.Errors) + "; registration errors=" + string.Join(" | ", registered.Errors));
            Assert(resolver.TryResolve(
                    new GuestImportRequest("armygame.dll", "ArmyInitialize", null), out var byName) &&
                   byName == image.ImageBase + 0x1100,
                "The named export did not resolve to its mapped guest address.");
            Assert(resolver.TryResolve(
                    new GuestImportRequest("armygame.dll", null, 2), out var byOrdinal) &&
                   byOrdinal == image.ImageBase + 0x1110,
                "The ordinal-only lookup did not resolve to its mapped guest address.");
            Assert(image.Unmap(), "The guest PE should unmap after export registration.");
            var staleRegistration = new GuestPeExportRegistrar().Register(
                resolver, "stale.dll", image, inspected);
            Assert(!staleRegistration.Success,
                "An unmapped image must not register stale guest function addresses.");
            Assert(resolver.UnregisterModule("armygame.dll") &&
                   !resolver.TryResolve(new GuestImportRequest("armygame.dll", "ArmyInitialize", null), out _),
                "Unloading a guest module must remove its exported addresses from the resolver.");
        }
        finally
        {
            if (image.IsMapped)
                Assert(image.Unmap(), "The mapped guest PE should unmap cleanly.");
        }
    }),
    ("Reject malformed forwarded PE exports", () =>
    {
        var bytes = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x1000u).CopyTo(bytes, 0x108);
        BitConverter.GetBytes(0x80u).CopyTo(bytes, 0x10C);
        BitConverter.GetBytes(1u).CopyTo(bytes, 0x210);
        BitConverter.GetBytes(1u).CopyTo(bytes, 0x214);
        BitConverter.GetBytes(0u).CopyTo(bytes, 0x218);
        BitConverter.GetBytes(0x1040u).CopyTo(bytes, 0x21C);
        BitConverter.GetBytes(0x1070u).CopyTo(bytes, 0x240);
        System.Text.Encoding.ASCII.GetBytes("not-a-forwarder\0").CopyTo(bytes, 0x270);

        var result = new GuestPeExportInspector().Inspect(bytes);
        Assert(!result.Success && result.Exports.Count == 0,
            "A forwarded export without a module.symbol target must be rejected.");
    }),
    ("Prevent guest module unload while another image depends on its exports", () =>
    {
        var resolver = new GuestImportResolver();
        resolver.RegisterModule("kernel.dll", [new GuestExport("KernelCall", 1, 0x200000000)]);
        Assert(resolver.TryAcquireModuleReferences(["kernel.dll"], out var lease) && lease is not null,
            "A registered guest dependency should be pinnable.");
        Assert(!resolver.UnregisterModule("kernel.dll"),
            "A guest module with active dependents must not be unloaded.");
        lease!.Dispose();
        Assert(resolver.UnregisterModule("kernel.dll"),
            "A guest module should become unloadable after its dependency lease is released.");
    }),
    ("Release imported guest module references when a dependent PE unloads", () =>
    {
        var bytes = CreatePe32PlusFixtureWithDataSection();
        BitConverter.GetBytes(0x1100u).CopyTo(bytes, 0x110);
        BitConverter.GetBytes(40u).CopyTo(bytes, 0x114);
        BitConverter.GetBytes(0x1180u).CopyTo(bytes, 0x300);
        BitConverter.GetBytes(0x1140u).CopyTo(bytes, 0x30C);
        BitConverter.GetBytes(0x2000u).CopyTo(bytes, 0x310); // IAT in non-executable .data.
        BitConverter.GetBytes(0x1150u).CopyTo(bytes, 0x380);
        BitConverter.GetBytes(0UL).CopyTo(bytes, 0x388);
        System.Text.Encoding.ASCII.GetBytes("xboxkrnl.exe\0").CopyTo(bytes, 0x340);
        System.Text.Encoding.ASCII.GetBytes("KeQueryPerformanceCounter\0").CopyTo(bytes, 0x352);

        var memory = new GuestAddressSpace();
        var serviceCode = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Execute, "guest-kernel-service", 0x0000000200000000);
        var resolver = new GuestImportResolver();
        resolver.RegisterModule("xboxkrnl.exe",
            [new GuestExport("KeQueryPerformanceCounter", 1, serviceCode)]);

        var loaded = new GuestPeModuleLoader().Load(bytes, memory, resolver, "sample.exe");
        Assert(loaded.Success && loaded.Module is not null,
            "A PE with a registered guest platform import should load successfully. Errors=" + string.Join(" | ", loaded.Errors));
        var module = loaded.Module!;
        try
        {
            Assert(!resolver.UnregisterModule("xboxkrnl.exe"),
                "The imported kernel service module must stay registered while the PE is loaded.");
            Assert(module.Unload(), "The dependent guest PE should unload successfully.");
            Assert(resolver.UnregisterModule("xboxkrnl.exe"),
                "Unloading the dependent PE must release its imported module reference.");
        }
        finally
        {
            if (module.IsLoaded) module.Unload();
        }
        Assert(memory.AllocatedBytes == GuestAddressSpace.PageSize,
            "Unloading the dependent PE must preserve the independently owned kernel service memory.");
    }),
    ("Load and unload a guest PE module with export lifetime cleanup", () =>
    {
        var bytes = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x1000u).CopyTo(bytes, 0x108);
        BitConverter.GetBytes(0x100u).CopyTo(bytes, 0x10C);
        BitConverter.GetBytes(1u).CopyTo(bytes, 0x210);
        BitConverter.GetBytes(2u).CopyTo(bytes, 0x214);
        BitConverter.GetBytes(1u).CopyTo(bytes, 0x218);
        BitConverter.GetBytes(0x1040u).CopyTo(bytes, 0x21C);
        BitConverter.GetBytes(0x1048u).CopyTo(bytes, 0x220);
        BitConverter.GetBytes(0x104Cu).CopyTo(bytes, 0x224);
        BitConverter.GetBytes(0x1100u).CopyTo(bytes, 0x240);
        BitConverter.GetBytes(0x1110u).CopyTo(bytes, 0x244);
        BitConverter.GetBytes(0x1050u).CopyTo(bytes, 0x248);
        BitConverter.GetBytes((ushort)0).CopyTo(bytes, 0x24C);
        System.Text.Encoding.ASCII.GetBytes("ArmyInitialize\0").CopyTo(bytes, 0x250);

        var memory = new GuestAddressSpace();
        var resolver = new GuestImportResolver();
        var loaded = new GuestPeModuleLoader().Load(bytes, memory, resolver, "armygame.dll");
        Assert(loaded.Success && loaded.Module is not null && loaded.Module.IsLoaded,
            "The guest PE module should map and register its exports.");
        var module = loaded.Module!;
        try
        {
            Assert(resolver.TryResolve(
                    new GuestImportRequest("armygame.dll", "ArmyInitialize", null), out var address) &&
                   address == module.Image.ImageBase + 0x1100,
                "The loaded module did not publish its named guest export.");
            Assert(resolver.TryResolve(
                    new GuestImportRequest("armygame.dll", null, 2), out var ordinalAddress) &&
                   ordinalAddress == module.Image.ImageBase + 0x1110,
                "The loaded module did not publish its ordinal-only guest export.");

            Assert(module.Unload() && !module.IsLoaded && !module.Image.IsMapped,
                "Unloading the guest module should release its mapped image.");
            Assert(!resolver.TryResolve(
                    new GuestImportRequest("armygame.dll", "ArmyInitialize", null), out _),
                "Unloading the module must remove all resolver addresses.");
        }
        finally
        {
            if (module.IsLoaded)
                module.Unload();
        }
        Assert(memory.AllocatedBytes == 0,
            "Loading and unloading the module must leave no guest allocations behind.");
    }),
    ("Roll back guest PE module load when an import is unresolved", () =>
    {
        var bytes = CreatePe32PlusFixtureWithDataSection();
        BitConverter.GetBytes(0x1100u).CopyTo(bytes, 0x110);
        BitConverter.GetBytes(40u).CopyTo(bytes, 0x114);
        BitConverter.GetBytes(0x1180u).CopyTo(bytes, 0x300);
        BitConverter.GetBytes(0x1140u).CopyTo(bytes, 0x30C);
        BitConverter.GetBytes(0x2000u).CopyTo(bytes, 0x310); // IAT in non-executable .data.
        BitConverter.GetBytes(0x1150u).CopyTo(bytes, 0x380);
        BitConverter.GetBytes(0x8000000000000007UL).CopyTo(bytes, 0x388);
        BitConverter.GetBytes(0UL).CopyTo(bytes, 0x390);
        System.Text.Encoding.ASCII.GetBytes("xboxkrnl.exe\0").CopyTo(bytes, 0x340);
        BitConverter.GetBytes((ushort)0).CopyTo(bytes, 0x350);
        System.Text.Encoding.ASCII.GetBytes("MissingKernelService\0").CopyTo(bytes, 0x352);

        var memory = new GuestAddressSpace();
        var resolver = new GuestImportResolver();
        var result = new GuestPeModuleLoader().Load(bytes, memory, resolver, "sample.exe");
        Assert(!result.Success && result.Module is null,
            "A module with an unresolved import must not be reported as loaded.");
        Assert(memory.AllocatedBytes == 0 && resolver.RegisteredModuleCount == 0,
            "Failed guest module loading must release all allocations and remove its export registration.");
    }),
    ("Inspect AMD64 PE imports by name and ordinal without loading DLLs", () =>
    {
        var bytes = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x1100u).CopyTo(bytes, 0x110); // Import directory RVA.
        BitConverter.GetBytes(40u).CopyTo(bytes, 0x114);
        BitConverter.GetBytes(0x1180u).CopyTo(bytes, 0x300); // OriginalFirstThunk.
        BitConverter.GetBytes(0x1140u).CopyTo(bytes, 0x30C); // Module name.
        BitConverter.GetBytes(0x1160u).CopyTo(bytes, 0x310); // FirstThunk / IAT.
        BitConverter.GetBytes(0x1150u).CopyTo(bytes, 0x380); // Import-by-name RVA.
        BitConverter.GetBytes(0x8000000000000007UL).CopyTo(bytes, 0x388); // Ordinal 7.
        BitConverter.GetBytes(0UL).CopyTo(bytes, 0x390); // End of lookup table.
        System.Text.Encoding.ASCII.GetBytes("xboxkrnl.exe\0").CopyTo(bytes, 0x340);
        BitConverter.GetBytes((ushort)0).CopyTo(bytes, 0x350); // Hint.
        System.Text.Encoding.ASCII.GetBytes("KeQueryPerformanceCounter\0").CopyTo(bytes, 0x352);

        var result = new GuestPeImportInspector().Inspect(bytes);
        Assert(result.Success && result.Imports.Count == 2,
            "The import inspector should read both entries in a valid descriptor.");
        Assert(result.Imports[0].Module == "xboxkrnl.exe" &&
               result.Imports[0].Name == "KeQueryPerformanceCounter" &&
               result.Imports[0].IatRva == 0x1160,
            "The named import or its IAT RVA was decoded incorrectly.");
        Assert(result.Imports[1].Ordinal == 7 && result.Imports[1].IatRva == 0x1168,
            "The ordinal import or its IAT RVA was decoded incorrectly.");
    }),
    ("Reject unterminated PE import descriptor tables", () =>
    {
        var bytes = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x1100u).CopyTo(bytes, 0x110);
        BitConverter.GetBytes(20u).CopyTo(bytes, 0x114);
        BitConverter.GetBytes(0x1180u).CopyTo(bytes, 0x300);
        BitConverter.GetBytes(0x1140u).CopyTo(bytes, 0x30C);
        BitConverter.GetBytes(0x1160u).CopyTo(bytes, 0x310);
        var result = new GuestPeImportInspector().Inspect(bytes);
        Assert(!result.Success && result.Errors.Count > 0,
            "An import directory without a terminating descriptor must fail safely.");
    }),

    ("Resolve ARMY-owned guest imports without loading host DLLs", () =>
    {
        var resolver = new GuestImportResolver();
        Assert(resolver.RegisterModule("xam", new[]
        {
            new GuestExport("XamGetSystemVersion", 7, 0x0000000100001000),
            new GuestExport("XamGetMemoryStatus", 8, 0x0000000100002000)
        }), "A new guest platform module should register.");
        Assert(!resolver.RegisterModule("XAM.DLL", Array.Empty<GuestExport>()),
            "Module registration must reject duplicate normalized names.");
        Assert(resolver.TryResolve(new GuestImportRequest("xam.dll", "XamGetSystemVersion", null), out var byName) &&
               byName == 0x0000000100001000,
            "Named guest imports should resolve case-insensitively by module.");
        Assert(resolver.TryResolve(new GuestImportRequest("XAM", null, 8), out var byOrdinal) &&
               byOrdinal == 0x0000000100002000,
            "Ordinal guest imports should resolve.");
        Assert(!resolver.TryResolve(new GuestImportRequest("kernel32.dll", "LoadLibraryW", null), out _),
            "Unregistered host DLLs must never be loaded implicitly.");
    }),
    ("Preserve explicit Xbox kernel executable module names", () =>
    {
        var resolver = new GuestImportResolver();
        resolver.RegisterModule("xboxkrnl.exe", new[]
        {
            new GuestExport("KeQueryPerformanceCounter", 1, 0x0000000200001000)
        });
        Assert(resolver.TryResolve(
            new GuestImportRequest("XBOXKRNL.EXE", "KeQueryPerformanceCounter", null),
            out var address) && address == 0x0000000200001000,
            "An explicit .exe guest module name must be preserved during normalization.");
    }),
    ("Resolve guest import sets atomically", () =>
    {
        var resolver = new GuestImportResolver();
        resolver.RegisterModule("xboxkrnl.exe", new[]
        {
            new GuestExport("KeQueryPerformanceCounter", 1, 0x0000000200001000)
        });
        var requests = new[]
        {
            new GuestImportRequest("xboxkrnl.exe", "KeQueryPerformanceCounter", null),
            new GuestImportRequest("xboxkrnl.exe", "MissingService", null)
        };
        Assert(!resolver.TryResolveAll(requests, out var addresses, out var unresolved),
            "An import set with a missing service must fail.");
        Assert(addresses.Count == 0 && unresolved?.Name == "MissingService",
            "A failed import set must not expose a partial address table.");
        var valid = new[] { requests[0] };
        Assert(resolver.TryResolveAll(valid, out addresses, out unresolved) &&
               addresses.SequenceEqual(new ulong[] { 0x0000000200001000 }) && unresolved is null,
            "A complete import set should resolve in request order.");
    }),

    ("Reject missing game directory", () =>
    {
        var result = new GameInstallationInspector().Inspect(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        Assert(!result.IsValid, "A missing directory must not be a valid installation.");
    }),
    ("Find a supported executable in a nested folder", () =>
    {
        using var temp = new TemporaryDirectory();
        Directory.CreateDirectory(Path.Combine(temp.Path, "Content", "Binaries", "Win64"));
        File.WriteAllText(Path.Combine(temp.Path, "random-updater.exe"), "not a game");
        var expected = Path.Combine(temp.Path, "Content", "Binaries", "Win64", "GTA6.exe");
        File.WriteAllText(expected, "test");
        var result = new GameInstallationInspector().Inspect(temp.Path);
        Assert(result.IsValid, "The known nested game executable should be found.");
        Assert(string.Equals(Path.GetFullPath(expected), result.ExecutablePath, StringComparison.OrdinalIgnoreCase),
            "The inspector returned an unexpected executable.");
    }),
    ("Ignore arbitrary executable names", () =>
    {
        using var temp = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(temp.Path, "setup.exe"), "not a game");
        var result = new GameInstallationInspector().Inspect(temp.Path);
        Assert(!result.IsValid, "An arbitrary EXE must not be accepted as the game.");
    }),
    ("Inspect PE32+ metadata without executing guest code", () =>
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "sample.exe");
        var image = new byte[0x400];
        image[0] = (byte)'M'; image[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(image, 0x3C);
        BitConverter.GetBytes(0x00004550u).CopyTo(image, 0x80);
        BitConverter.GetBytes((ushort)0x8664).CopyTo(image, 0x84);
        BitConverter.GetBytes((ushort)1).CopyTo(image, 0x86);
        BitConverter.GetBytes((ushort)0xF0).CopyTo(image, 0x94);
        BitConverter.GetBytes((ushort)0x20B).CopyTo(image, 0x98);
        BitConverter.GetBytes(0x1000u).CopyTo(image, 0xA8);
        BitConverter.GetBytes(0x0000000140000000UL).CopyTo(image, 0xB0);
        BitConverter.GetBytes(16u).CopyTo(image, 0x104);
        BitConverter.GetBytes(0x200u).CopyTo(image, 0x190);
        BitConverter.GetBytes(0x1000u).CopyTo(image, 0x194);
        BitConverter.GetBytes(0x200u).CopyTo(image, 0x198);
        BitConverter.GetBytes(0x200u).CopyTo(image, 0x19C);
        File.WriteAllBytes(path, image);

        var result = new GuestExecutableInspector().Inspect(path);
        Assert(result.IsRecognized && result.Format == "PE32+", "The PE32+ fixture should be recognized.");
        Assert(result.Machine == "AMD64" && result.SectionCount == 1, "The PE machine and section count should be decoded.");
        Assert(result.EntryPointRva == 0x1000u && result.ImageBase == 0x0000000140000000UL,
            "The PE entry point and image base should be decoded.");
    }),
    ("Inspect AMD64 base-relocation blocks without applying them", () =>
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "relocations.exe");
        var image = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x1100u).CopyTo(image, 0x130); // Base relocation directory RVA.
        BitConverter.GetBytes(12u).CopyTo(image, 0x134);
        BitConverter.GetBytes(0x1000u).CopyTo(image, 0x300); // Page RVA.
        BitConverter.GetBytes(12u).CopyTo(image, 0x304); // Block size.
        BitConverter.GetBytes((ushort)0xA010).CopyTo(image, 0x308); // DIR64 at RVA 0x1010.
        BitConverter.GetBytes((ushort)0).CopyTo(image, 0x30A); // ABSOLUTE padding.
        File.WriteAllBytes(path, image);

        var result = new GuestExecutableInspector().Inspect(path);
        Assert(result.IsRecognized, "A valid PE32+ image with relocations should be recognized.");
        Assert(result.RelocationDirectoryRva == 0x1100u && result.RelocationDirectorySize == 12u,
            "The base-relocation directory coordinates should be decoded.");
        Assert(result.RelocationEntryCount == 1 && result.RelocationTypes.Contains((ushort)10),
            "The DIR64 relocation entry should be identified.");
        Assert(!result.Errors.Any(), "Valid relocation metadata must not produce errors.");
    }),
    ("Report malformed PE base-relocation blocks safely", () =>
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "bad-relocations.exe");
        var image = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x1100u).CopyTo(image, 0x130);
        BitConverter.GetBytes(8u).CopyTo(image, 0x134);
        BitConverter.GetBytes(0x1000u).CopyTo(image, 0x300);
        BitConverter.GetBytes(6u).CopyTo(image, 0x304); // Invalid: smaller than the block header.
        File.WriteAllBytes(path, image);

        var result = new GuestExecutableInspector().Inspect(path);
        Assert(result.IsRecognized && result.Warnings.Any(w => w.Contains("malformed", StringComparison.OrdinalIgnoreCase)),
            "A malformed relocation block should be reported as a warning, not crash inspection.");
    }),
    ("Reject malformed executable headers safely", () =>
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "broken.exe");
        File.WriteAllBytes(path, new byte[] { (byte)'M', (byte)'Z', 0, 0, 0, 0 });
        var result = new GuestExecutableInspector().Inspect(path);
        Assert(!result.IsRecognized && result.Errors.Count > 0,
            "Truncated executable headers must return a diagnostic instead of throwing.");
    }),
    ("Map an AMD64 PE32+ image into isolated guest memory", () =>
    {
        var memory = new GuestAddressSpace();
        var imageBytes = CreatePe32PlusFixture();
        var result = new GuestPeImageMapper().Map(imageBytes, memory);
        Assert(result.Success && result.Image is not null, "A valid AMD64 PE32+ image should map.");
        Assert(result.Limitations.Count >= 4, "The mapper must report unsupported loader operations explicitly.");
        var mapped = result.Image!;
        Assert(mapped.ImageBase == 0x0000000140000000UL && mapped.EntryPoint == 0x0000000140001000UL,
            "The mapped image base or entry point is incorrect.");
        Assert(memory.Read(mapped.EntryPoint, 4).SequenceEqual(new byte[] { 0x90, 0x90, 0xC3, 0x00 }),
            "The executable section bytes were not copied correctly.");
        Assert(memory.IsAccessible(mapped.EntryPoint, 1, GuestMemoryAccess.Execute),
            "The executable section must have execute permission.");
        Assert(!memory.IsAccessible(mapped.EntryPoint, 1, GuestMemoryAccess.Write),
            "The executable section must not be writable.");
        Assert(memory.IsAccessible(mapped.ImageBase, 1, GuestMemoryAccess.Read) &&
               !memory.IsAccessible(mapped.ImageBase, 1, GuestMemoryAccess.Write),
            "Mapped PE headers must be read-only.");
        Assert(mapped.Unmap() && memory.AllocatedBytes == 0,
            "Unmapping must release all guest allocations.");
    }),
    ("Apply AMD64 DIR64 relocations when mapping away from the preferred base", () =>
    {
        var memory = new GuestAddressSpace();
        var bytes = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x1100u).CopyTo(bytes, 0x130);
        BitConverter.GetBytes(12u).CopyTo(bytes, 0x134);
        BitConverter.GetBytes(0x1000u).CopyTo(bytes, 0x300);
        BitConverter.GetBytes(12u).CopyTo(bytes, 0x304);
        BitConverter.GetBytes((ushort)0xA010).CopyTo(bytes, 0x308);
        BitConverter.GetBytes((ushort)0).CopyTo(bytes, 0x30A);
        BitConverter.GetBytes(0x0000000140001234UL).CopyTo(bytes, 0x210);

        const ulong relocatedBase = 0x0000000150000000UL;
        var result = new GuestPeImageMapper().Map(bytes, memory, relocatedBase);
        Assert(result.Success && result.Image is not null,
            "A valid AMD64 image with DIR64 relocations should map at an alternate base.");
        Assert(result.Image!.ImageBase == relocatedBase &&
               memory.ReadUInt64(relocatedBase + 0x1010) == 0x0000000150001234UL,
            "The DIR64 pointer should be adjusted by the image-base delta.");
        Assert(result.Image.Unmap() && memory.AllocatedBytes == 0,
            "The relocated image should release every guest allocation when unmapped.");
    }),
    ("Reject alternate PE load bases when relocations are unavailable", () =>
    {
        var memory = new GuestAddressSpace();
        var result = new GuestPeImageMapper().Map(
            CreatePe32PlusFixture(), memory, 0x0000000150000000UL);
        Assert(!result.Success && result.Errors.Count > 0 && memory.AllocatedBytes == 0,
            "An image without a relocation directory must not be loaded at a different base.");
    }),
    ("Reject unsupported AMD64 relocation types", () =>
    {
        var memory = new GuestAddressSpace();
        var bytes = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x1100u).CopyTo(bytes, 0x130);
        BitConverter.GetBytes(12u).CopyTo(bytes, 0x134);
        BitConverter.GetBytes(0x1000u).CopyTo(bytes, 0x300);
        BitConverter.GetBytes(12u).CopyTo(bytes, 0x304);
        BitConverter.GetBytes((ushort)0x3010).CopyTo(bytes, 0x308); // HIGHLOW is not valid for this AMD64 mapper.
        BitConverter.GetBytes((ushort)0).CopyTo(bytes, 0x30A);

        var result = new GuestPeImageMapper().Map(bytes, memory, 0x0000000150000000UL);
        Assert(!result.Success && memory.AllocatedBytes == 0,
            "Unsupported relocation types must fail before any guest allocation is retained.");
    }),
    ("Reject PE image-base collisions without disturbing existing memory", () =>
    {
        var memory = new GuestAddressSpace();
        var reserved = memory.Allocate(GuestAddressSpace.PageSize,
            preferredAddress: 0x0000000140000000UL);
        var result = new GuestPeImageMapper().Map(CreatePe32PlusFixture(), memory);
        Assert(!result.Success && memory.AllocatedBytes == GuestAddressSpace.PageSize,
            "A preferred-base collision must fail without leaking or freeing another region.");
        Assert(memory.Free(reserved), "The pre-existing guest allocation should remain intact.");
    }),
    ("Release partial PE mappings when the guest memory budget is exhausted", () =>
    {
        var memory = new GuestAddressSpace(maximumBytes: GuestAddressSpace.PageSize);
        var result = new GuestPeImageMapper().Map(CreatePe32PlusFixture(), memory);
        Assert(!result.Success && memory.AllocatedBytes == 0,
            "A failed multi-region map must release its already allocated headers.");
    }),
    ("Reject PE raw sections overlapping the headers", () =>
    {
        var memory = new GuestAddressSpace();
        var bytes = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x100u).CopyTo(bytes, 0x19C);
        var result = new GuestPeImageMapper().Map(bytes, memory);
        Assert(!result.Success && memory.AllocatedBytes == 0,
            "Raw section data must not overlap the PE headers.");
    }),
    ("Reject PE sections that point beyond the file", () =>
    {
        var memory = new GuestAddressSpace();
        var bytes = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x3F0u).CopyTo(bytes, 0x19C);
        var result = new GuestPeImageMapper().Map(bytes, memory);
        Assert(!result.Success && memory.AllocatedBytes == 0,
            "Out-of-file section data must be rejected before mapping.");
    }),
    ("Reject unsupported PE section alignment", () =>
    {
        var memory = new GuestAddressSpace();
        var bytes = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x1800u).CopyTo(bytes, 0xB8);
        var result = new GuestPeImageMapper().Map(bytes, memory);
        Assert(!result.Success && memory.AllocatedBytes == 0,
            "Non-power-of-two section alignment must be rejected before mapping.");
    }),
    ("Reject writable-executable PE sections", () =>
    {
        var memory = new GuestAddressSpace();
        var bytes = CreatePe32PlusFixture(0xE0000020);
        var result = new GuestPeImageMapper().Map(bytes, memory);
        Assert(!result.Success && result.Errors.Count > 0 && memory.AllocatedBytes == 0,
            "W+X sections must be rejected before allocating guest memory.");
    }),
    ("Allocate, write and read guest virtual memory", () =>
    {
        var memory = new GuestAddressSpace();
        var address = memory.Allocate(128, name: "test-data");
        var payload = new byte[] { 1, 2, 3, 4, 5 };
        memory.Write(address + 17, payload);
        var actual = memory.Read(address + 17, payload.Length);
        Assert(actual.SequenceEqual(payload), "Guest memory roundtrip returned different bytes.");
        Assert(memory.AllocatedBytes == GuestAddressSpace.PageSize,
            "Guest allocations must be page-aligned and accounted.");
        Assert(memory.IsAccessible(address, 128, GuestMemoryAccess.Read | GuestMemoryAccess.Write),
            "The default data region should permit reads and writes.");
    }),
    ("Read and write typed little-endian guest values", () =>
    {
        var memory = new GuestAddressSpace();
        var address = memory.Allocate(GuestAddressSpace.PageSize);
        memory.WriteUInt16(address, 0x1234);
        memory.WriteUInt32(address + 2, 0x89ABCDEF);
        memory.WriteUInt64(address + 6, 0x0123456789ABCDEF);
        Assert(memory.ReadUInt16(address) == 0x1234, "UInt16 guest values must use little-endian encoding.");
        Assert(memory.ReadUInt32(address + 2) == 0x89ABCDEF, "UInt32 guest values must use little-endian encoding.");
        Assert(memory.ReadUInt64(address + 6) == 0x0123456789ABCDEF, "UInt64 guest values must use little-endian encoding.");
    }),
    ("Fetch guest instructions using execute permission", () =>
    {
        var memory = new GuestAddressSpace();
        var address = memory.Allocate(GuestAddressSpace.PageSize);
        memory.Write(address, new byte[] { 0x90, 0xC3 });
        memory.Protect(address, 2, GuestMemoryAccess.Execute);
        Assert(memory.ReadExecutable(address, 2).SequenceEqual(new byte[] { 0x90, 0xC3 }),
            "Instruction fetch must accept executable pages.");
        var dataReadBlocked = false;
        try { _ = memory.Read(address, 1); }
        catch (AccessViolationException) { dataReadBlocked = true; }
        Assert(dataReadBlocked, "Execute-only pages must not silently permit ordinary data reads.");
    }),
    ("Read bounded UTF-8 guest strings safely", () =>
    {
        var memory = new GuestAddressSpace();
        var address = memory.Allocate(GuestAddressSpace.PageSize);
        memory.Write(address, System.Text.Encoding.UTF8.GetBytes("ARMY Native ✓\0"));
        Assert(memory.ReadNullTerminatedUtf8(address, 32) == "ARMY Native ✓",
            "A valid null-terminated UTF-8 guest string should decode.");
        var missingTerminator = false;
        try { _ = memory.ReadNullTerminatedUtf8(address, 3); }
        catch (InvalidDataException) { missingTerminator = true; }
        Assert(missingTerminator, "A string without a terminator inside the limit must be rejected.");
        var invalidUtf8 = false;
        memory.Write(address + 64, new byte[] { 0xFF, 0x00 });
        try { _ = memory.ReadNullTerminatedUtf8(address + 64, 2); }
        catch (InvalidDataException) { invalidUtf8 = true; }
        Assert(invalidUtf8, "Invalid UTF-8 guest strings must be rejected.");
    }),
    ("Enforce guest memory permissions and W^X", () =>
    {
        var memory = new GuestAddressSpace();
        var address = memory.Allocate(64, GuestMemoryAccess.Read | GuestMemoryAccess.Write);
        memory.Write(address, new byte[] { 0xC3 });
        memory.Protect(address, 1, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);
        Assert(memory.IsAccessible(address, 1, GuestMemoryAccess.Execute),
            "Executable pages should be reported as executable.");
        var writeBlocked = false;
        try { memory.Write(address, new byte[] { 0x90 }); }
        catch (AccessViolationException) { writeBlocked = true; }
        Assert(writeBlocked, "Writes to read/execute pages must be rejected.");
        var wxBlocked = false;
        try { memory.Protect(address, 1, GuestMemoryAccess.Read | GuestMemoryAccess.Write | GuestMemoryAccess.Execute); }
        catch (ArgumentException) { wxBlocked = true; }
        Assert(wxBlocked, "Writable+executable pages must be rejected.");
    }),
    ("Reject unmapped and cross-region guest memory access", () =>
    {
        var memory = new GuestAddressSpace();
        var first = memory.Allocate(GuestAddressSpace.PageSize);
        var second = memory.Allocate(GuestAddressSpace.PageSize);
        Assert(second >= first + GuestAddressSpace.PageSize,
            "Automatically allocated guest regions must not overlap.");
        var blocked = false;
        try { _ = memory.Read(first + GuestAddressSpace.PageSize - 2, 4); }
        catch (AccessViolationException) { blocked = true; }
        Assert(blocked, "A read crossing a region boundary must be rejected.");
        Assert(!memory.TryRead(0x10, new byte[4]), "TryRead must fail for unmapped addresses.");
    }),
    ("Free guest regions and enforce allocation budget", () =>
    {
        var memory = new GuestAddressSpace(maximumBytes: GuestAddressSpace.PageSize);
        var address = memory.Allocate(1);
        var exhausted = false;
        try { _ = memory.Allocate(1); }
        catch (OutOfMemoryException) { exhausted = true; }
        Assert(exhausted, "The configured guest allocation budget must be enforced.");
        Assert(memory.Free(address), "A live guest region should be freeable.");
        Assert(!memory.Free(address), "Freeing the same guest region twice must report false.");
        Assert(memory.AllocatedBytes == 0, "Free must release the allocation budget.");
        _ = memory.Allocate(1);
    }),
    ("Reject overlapping or unaligned preferred guest addresses", () =>
    {
        var memory = new GuestAddressSpace();
        var address = memory.Allocate(GuestAddressSpace.PageSize);
        var overlapBlocked = false;
        try { _ = memory.Allocate(GuestAddressSpace.PageSize, preferredAddress: address); }
        catch (InvalidOperationException) { overlapBlocked = true; }
        var alignmentBlocked = false;
        try { _ = memory.Allocate(GuestAddressSpace.PageSize, preferredAddress: address + 1); }
        catch (ArgumentException) { alignmentBlocked = true; }
        Assert(overlapBlocked && alignmentBlocked,
            "Overlapping and unaligned preferred ranges must be rejected.");
    }),
    ("Register only the ARMY Native backend", () =>
    {
        var backends = new RuntimeBackendRegistry().Backends;
        Assert(backends.Count == 1 && backends[0].Descriptor.Id == "army-native",
            "The default registry must not include third-party compatibility backends.");
    }),
    ("Keep ARMY Native non-launchable until implemented", () =>
    {
        using var temp = new TemporaryDirectory();
        var gameDirectory = Path.Combine(temp.Path, "Game");
        var runtimeDirectory = Path.Combine(temp.Path, "Runtime");
        Directory.CreateDirectory(gameDirectory);
        Directory.CreateDirectory(runtimeDirectory);
        File.WriteAllText(Path.Combine(gameDirectory, "GTA6.exe"), "game");
        var threw = false;
        try { _ = new ArmyCore().CreateLaunchPlan(gameDirectory, "series-s", runtimeDirectory); }
        catch (NotSupportedException) { threw = true; }
        Assert(threw, "ARMY Native must not be exposed as a working runtime.");
    }),
    ("Validate guest GPU resource lifetime and command ordering", () =>
    {
        var stream = new GuestGpuCommandStream();
        var result = stream.Validate(new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 1, Size: 4096),
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 2, Size: 4096),
            new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 1, Before: GuestGpuResourceState.Common, After: GuestGpuResourceState.CopySource),
            new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 2, Before: GuestGpuResourceState.Common, After: GuestGpuResourceState.CopyDestination),
            new GuestGpuCommand(GuestGpuCommandKind.CopyBuffer, Resource: 1, OtherResource: 2, Size: 1024),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 1),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 2)
        });
        Assert(result.IsValid && result.CommandsValidated == 7,
            "A correctly ordered create/transition/copy/destroy stream should validate.");
    }),
    ("Reject invalid guest GPU handles, states and out-of-bounds copies", () =>
    {
        var stream = new GuestGpuCommandStream();
        var result = stream.Validate(new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 7, Size: 64),
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 99, Size: 8),
            new GuestGpuCommand(GuestGpuCommandKind.CopyBuffer, Resource: 7, OtherResource: 99, Offset: 60, Size: 16),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 123)
        });
        Assert(!result.IsValid && result.Errors.Count >= 3,
            "Invalid handles, wrong states and out-of-range operations must be rejected.");
    }),
    ("Bound aggregate guest GPU buffer memory and release budget on destroy", () =>
    {
        var stream = new GuestGpuCommandStream();
        var overBudget = stream.Validate(new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 1, Size: GuestGpuCommandStream.MaximumBufferBytes),
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 2, Size: GuestGpuCommandStream.MaximumBufferBytes),
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 3, Size: 1)
        });
        Assert(!overBudget.IsValid && overBudget.Errors.Any(error => error.Contains("total guest buffer allocation")),
            "The aggregate guest allocation budget must reject allocations beyond the configured cap.");

        var reclaimed = stream.Validate(new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 1, Size: GuestGpuCommandStream.MaximumBufferBytes),
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 2, Size: GuestGpuCommandStream.MaximumBufferBytes),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 1),
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 3, Size: GuestGpuCommandStream.MaximumBufferBytes)
        });
        Assert(reclaimed.IsValid,
            "Destroying a guest buffer must release its accounting budget for later allocations.");
    }),
    ("Enforce the guest GPU resource handle count limit", () =>
    {
        var commands = Enumerable.Range(1, GuestGpuCommandStream.MaximumResources + 1)
            .Select(id => new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer,
                Resource: (uint)id, Size: 1))
            .ToArray();
        var result = new GuestGpuCommandStream().Validate(commands);
        Assert(!result.IsValid && result.Errors.Any(error => error.Contains("resource count")),
            "The guest command validator must cap live resource handles.");
    }),
    ("Reject null entries in guest GPU command streams", () =>
    {
        var result = new GuestGpuCommandStream().Validate(new GuestGpuCommand[] { null! });
        Assert(!result.IsValid && result.Errors.Any(error => error.Contains("entry is null")),
            "A malformed stream containing a null command must fail validation instead of throwing.");
    }),
    ("Reject zero-sized and oversized guest GPU allocations", () =>
    {
        var stream = new GuestGpuCommandStream();
        var result = stream.Validate(new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 1, Size: 0),
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 2, Size: GuestGpuCommandStream.MaximumBufferBytes + 1)
        });
        Assert(!result.IsValid && result.Errors.Count == 2,
            "Zero-sized and oversized guest allocations must be rejected.");
    })
,
    ("Translate validated guest GPU resource, dispatch and draw commands", () =>
    {
        var commands = new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 11, Size: 4096),
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 12, Size: 4096),
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 13, Size: 256),
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 14, Size: 256),
            new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 11, Before: GuestGpuResourceState.Common, After: GuestGpuResourceState.CopySource),
            new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 12, Before: GuestGpuResourceState.Common, After: GuestGpuResourceState.CopyDestination),
            new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 13, Before: GuestGpuResourceState.Common, After: GuestGpuResourceState.UnorderedAccess),
            new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 14, Before: GuestGpuResourceState.Common, After: GuestGpuResourceState.RenderTarget),
            new GuestGpuCommand(GuestGpuCommandKind.CopyBuffer, Resource: 11, OtherResource: 12, Offset: 64, OtherOffset: 128, Size: 512),
            new GuestGpuCommand(GuestGpuCommandKind.Dispatch, Resource: 13, X: 4, Y: 2, Z: 1),
            new GuestGpuCommand(GuestGpuCommandKind.Draw, Resource: 14, X: 3, Y: 1),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 11),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 12),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 13),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 14)
        };

        var result = new D3D12GuestCommandTranslator().Translate(commands);
        Assert(result.IsValid && result.Commands.Count == commands.Length,
            "A valid guest command stream should translate one-for-one into a D3D12 plan.");

        var copy = result.Commands.Single(command => command.Kind == D3D12PlannedCommandKind.CopyBuffer);
        Assert(copy.Resource == 11 && copy.OtherResource == 12 &&
               copy.Offset == 64 && copy.OtherOffset == 128 && copy.Size == 512,
            "Buffer-copy handles and byte ranges must survive translation.");

        var dispatch = result.Commands.Single(command => command.Kind == D3D12PlannedCommandKind.Dispatch);
        Assert(dispatch.Resource == 13 && dispatch.X == 4 && dispatch.Y == 2 && dispatch.Z == 1,
            "Compute dispatch dimensions and UAV handle must survive translation.");

        var draw = result.Commands.Single(command => command.Kind == D3D12PlannedCommandKind.Draw);
        Assert(draw.Resource == 14 && draw.X == 3 && draw.Y == 1,
            "Draw vertex/instance counts and render-target handle must survive translation.");

        Assert(D3D12GuestCommandTranslator.TryMapResourceState(
                   GuestGpuResourceState.ShaderRead, out var shaderRead) &&
               shaderRead == D3D12ResourceState.ShaderRead,
            "Guest shader-read state must map to the combined D3D12 shader-resource state.");
    }),
    ("Validate guest GPU upload payloads before native allocation", () =>
    {
        var plan = new D3D12GuestCommandTranslator().Translate(new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 21, Size: 256),
            new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 21,
                Before: GuestGpuResourceState.Common, After: GuestGpuResourceState.CopySource),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 21)
        });
        Assert(plan.IsValid, "The upload validation fixture should translate.");

        var valid = D3D12GuestCommandExecutor.ValidateInitialData(plan,
            new Dictionary<uint, byte[]> { [21] = new byte[256] });
        Assert(valid.Count == 0,
            "Initial data for a resource that is later destroyed must still be accepted.");

        var oversized = D3D12GuestCommandExecutor.ValidateInitialData(plan,
            new Dictionary<uint, byte[]> { [21] = new byte[257] });
        Assert(oversized.Count == 1 && oversized[0].Contains("exceeding"),
            "Upload payloads larger than the created buffer must be rejected.");

        var unknown = D3D12GuestCommandExecutor.ValidateInitialData(plan,
            new Dictionary<uint, byte[]> { [99] = new byte[8] });
        Assert(unknown.Count == 1 && unknown[0].Contains("never created"),
            "Upload data for a handle absent from the plan must be rejected.");

        var empty = D3D12GuestCommandExecutor.ValidateInitialData(plan, null);
        Assert(empty.Count == 0,
            "Omitting optional initial data must remain valid.");
    }),
    ("Revalidate public D3D12 plans before native execution", () =>
    {
        var valid = new D3D12GuestCommandTranslator().Translate(new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 31, Size: 128),
            new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 31,
                Before: GuestGpuResourceState.Common, After: GuestGpuResourceState.CopySource),
            new GuestGpuCommand(GuestGpuCommandKind.DestroyResource, Resource: 31)
        });
        Assert(D3D12GuestCommandExecutor.ValidatePlan(valid).Count == 0,
            "A valid translated plan should pass the native-boundary validation.");

        var forged = new D3D12TranslationResult(true, new[]
        {
            new D3D12PlannedCommand(D3D12PlannedCommandKind.CreateBuffer, Resource: 32, Size: 128),
            new D3D12PlannedCommand(D3D12PlannedCommandKind.CopyBuffer,
                Resource: 32, OtherResource: 999, Size: 16)
        }, Array.Empty<string>());
        var errors = D3D12GuestCommandExecutor.ValidatePlan(forged);
        Assert(errors.Count > 0 && errors[0].Contains("copy destination"),
            "A caller-forged plan with a missing copy destination must be rejected.");

        var invalidState = new D3D12TranslationResult(true, new[]
        {
            new D3D12PlannedCommand(D3D12PlannedCommandKind.CreateBuffer, Resource: 33, Size: 128),
            new D3D12PlannedCommand(D3D12PlannedCommandKind.ResourceBarrier,
                Resource: 33, Before: D3D12ResourceState.Common, After: (D3D12ResourceState)0x2000)
        }, Array.Empty<string>());
        Assert(D3D12GuestCommandExecutor.ValidatePlan(invalidState).Count > 0,
            "Unsupported native resource states must be rejected before reaching D3D12.");
    }),
    ("Reject invalid guest GPU states before D3D12 translation", () =>
    {
        var commands = new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.CreateBuffer, Resource: 1, Size: 256),
            new GuestGpuCommand(GuestGpuCommandKind.Transition, Resource: 1,
                Before: GuestGpuResourceState.Common, After: (GuestGpuResourceState)999)
        };
        var result = new D3D12GuestCommandTranslator().Translate(commands);
        Assert(!result.IsValid && result.Commands.Count == 0 && result.Errors.Count > 0,
            "Invalid guest resource states must be rejected without producing a partial native plan.");

        var invalidDispatch = new GuestGpuCommandStream().Validate(new[]
        {
            new GuestGpuCommand(GuestGpuCommandKind.Dispatch, X: 0, Y: 1, Z: 1)
        });
        Assert(!invalidDispatch.IsValid,
            "Zero-sized compute dispatch dimensions must be rejected before translation.");
    }),
    ("Decode PM4 Type-2 and Type-3 packet framing", () =>
    {
        var decoder = new AmdPm4PacketDecoder();
        var words = new uint[] { 0x80000000, 0xC0011500, 0x00000001, 0x00000002 };
        var result = decoder.Decode(words);
        Assert(result.IsValid && result.Packets.Count == 2, "Valid Type-2 and Type-3 packets should decode.");
        Assert(result.Packets[1].Type == Pm4PacketType.Type3 &&
               result.Packets[1].Opcode == 0x15 && result.Packets[1].Payload.Count == 2,
            "Type-3 opcode and payload length were decoded incorrectly.");
    }),
    ("Reject truncated and reserved PM4 packets", () =>
    {
        var decoder = new AmdPm4PacketDecoder();
        var truncated = decoder.Decode(new uint[] { 0xC0021500, 0x00000001 });
        var reserved = decoder.Decode(new uint[] { 0x40000000 });
        Assert(!truncated.IsValid && truncated.Errors.Count == 1, "Truncated packets must be rejected.");
        Assert(!reserved.IsValid && reserved.Errors.Count == 1, "Reserved Type-1 packets must be rejected.");
    }),
    ("Reject oversized PM4 streams", () =>
    {
        var decoder = new AmdPm4PacketDecoder();
        var words = new uint[AmdPm4PacketDecoder.MaximumStreamDwords + 1];
        var result = decoder.Decode(words);
        Assert(!result.IsValid && result.Errors.Count == 1, "Oversized packet streams must be rejected.");
    }),
    ("Classify known PM4 opcodes without guessing unknown packets", () =>
    {
        var decoder = new AmdPm4PacketDecoder();
        var result = decoder.Decode(new uint[] { 0xC0001500, 0x00000001 });
        Assert(result.IsValid && result.Packets.Count == 1, "The dispatch packet should decode.");
        Assert(result.Packets[0].KnownOpcode?.Name == "DISPATCH_DIRECT" &&
               result.Packets[0].KnownOpcode?.Class == Pm4OpcodeClass.Dispatch,
            "Known dispatch opcode metadata was not attached.");
        Assert(!AmdPm4PacketDecoder.TryGetOpcodeInfo(0xFE, out _),
            "Unknown opcode IDs must remain unclassified.");
    }),
    ("Reject Type-2 packets with non-zero reserved bits", () =>
    {
        var decoder = new AmdPm4PacketDecoder();
        var result = decoder.Decode(new uint[] { 0x80000001 });
        Assert(!result.IsValid && result.Errors.Count == 1,
            "Type-2 reserved header bits must be zero.");
    }),
    ("Refuse guest PE execution when a platform import is unresolved", () =>
    {
        var bytes = CreatePe32PlusFixture();
        BitConverter.GetBytes(0x1100u).CopyTo(bytes, 0x110);
        BitConverter.GetBytes(40u).CopyTo(bytes, 0x114);
        BitConverter.GetBytes(0x1180u).CopyTo(bytes, 0x300);
        BitConverter.GetBytes(0x1140u).CopyTo(bytes, 0x30C);
        BitConverter.GetBytes(0x1160u).CopyTo(bytes, 0x310);
        BitConverter.GetBytes(0x1150u).CopyTo(bytes, 0x380);
        BitConverter.GetBytes(0UL).CopyTo(bytes, 0x388);
        System.Text.Encoding.ASCII.GetBytes("xboxkrnl.exe\0").CopyTo(bytes, 0x340);
        System.Text.Encoding.ASCII.GetBytes("MissingKernelService\0").CopyTo(bytes, 0x352);

        var memory = new GuestAddressSpace();
        var existing = memory.Allocate(GuestAddressSpace.PageSize, name: "pre-existing-region");
        var result = new GuestPeExecutionPipeline().Execute(bytes, memory,
            new GuestImportResolver(), maximumInstructions: 3);

        Assert(!result.Success && result.Execution is null && result.Errors.Count > 0,
            "The pipeline must refuse to execute a PE with an unresolved guest platform import.");
        Assert(result.CleanupSucceeded && memory.AllocatedBytes == GuestAddressSpace.PageSize,
            "A failed import bind must clean up the mapped image and preserve pre-existing memory.");
        Assert(memory.Free(existing), "The pre-existing guest allocation should remain intact.");
    }),
    ("Load bind and run a guest PE through the bounded execution pipeline", () =>
    {
        var memory = new GuestAddressSpace();
        var existing = memory.Allocate(GuestAddressSpace.PageSize, name: "pre-existing-region");
        var resolver = new GuestImportResolver();
        var result = new GuestPeExecutionPipeline().Execute(
            CreatePe32PlusFixture(), memory, resolver, maximumInstructions: 3);

        Assert(result.Success && result.Execution?.StopReason == GuestCpuRunStopReason.Returned,
            "The integrated pipeline should map a valid PE, bind its empty import table and run to RET.");
        Assert(result.ImageBase == 0x0000000140000000UL && result.Execution?.InstructionsExecuted == 3,
            "The integrated pipeline returned an unexpected image base or instruction count.");
        Assert(result.CleanupSucceeded && memory.AllocatedBytes == GuestAddressSpace.PageSize,
            "The pipeline must release its image and guest thread stack without freeing pre-existing memory.");
        Assert(memory.Free(existing), "The pre-existing guest allocation should remain valid after pipeline cleanup.");
    }),
    ("Execute AMD64 register moves and stack prologue/epilogue", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[]
        {
            0x48, 0x89, 0xD8, // MOV RAX, RBX
            0x55,             // PUSH RBP
            0x48, 0x89, 0xE5, // MOV RBP, RSP
            0x5D,             // POP RBP
            0xC3              // RET
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - sizeof(ulong);
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);
        var initial = new GuestCpuContext
        {
            Rip = code,
            Rsp = initialRsp,
            Rbp = 0xAABBCCDD,
            Rbx = 0x12345678
        };

        var result = new GuestCpuInterpreter().Run(memory, initial, 5);
        Assert(result.Success && result.InstructionsExecuted == 5,
            "The supported register and stack sequence should return successfully.");
        Assert(result.Context.Rax == 0x12345678 && result.Context.Rbp == 0xAABBCCDD,
            "Register-to-register MOV or PUSH/POP did not preserve the expected values.");
        Assert(result.Context.Rsp == initialRsp + sizeof(ulong) &&
               result.Context.Rip == GuestThreadContext.ReturnSentinel,
            "The stack prologue/epilogue or RET produced an incorrect guest stack pointer.");
    }),
    ("Execute AMD64 arithmetic, flags, conditional branches and CALL/RET", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[]
        {
            0x48, 0xB8, 0x05, 0, 0, 0, 0, 0, 0, 0, // MOV RAX, 5
            0x48, 0xBA, 0x02, 0, 0, 0, 0, 0, 0, 0, // MOV RDX, 2
            0x48, 0x39, 0xC0,                         // CMP RAX, RAX
            0x74, 0x03,                               // JZ +3 (skip XOR)
            0x48, 0x31, 0xC0,                         // XOR RAX, RAX
            0x48, 0x01, 0xD0,                         // ADD RAX, RDX
            0xE8, 0x07, 0, 0, 0,                     // CALL +7 to callee RET
            0xC3,                                     // RET to thread sentinel
            0x90, 0x90, 0x90, 0x90, 0x90,             // padding
            0x90,                                     // callee: NOP
            0xC3                                      // callee: RET
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - sizeof(ulong);
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 12);
        Assert(result.Success && result.Context.Rax == 7,
            "AMD64 CMP/JZ/ADD and CALL/RET should preserve the expected result.");
        Assert(result.InstructionsExecuted == 8 && result.Context.Rip == GuestThreadContext.ReturnSentinel,
            "The interpreter did not follow the expected branch/call/return sequence.");
        Assert(result.Context.Rsp == initialRsp + sizeof(ulong),
            "CALL/RET did not restore the guest stack pointer.");
    }),
    ("Execute AMD64 stack-frame and immediate arithmetic instructions", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[]
        {
            0x48, 0x83, 0xEC, 0x08, // SUB RSP, 8
            0x6A, 0x2A,             // PUSH 42
            0x58,                   // POP RAX
            0x48, 0x83, 0xC4, 0x08, // ADD RSP, 8
            0xC3                    // RET
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - sizeof(ulong);
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 8);
        Assert(result.Success && result.InstructionsExecuted == 5 && result.Context.Rax == 42,
            "SUB/ADD RSP and PUSH imm8/POP RAX should execute with the expected value.");
        Assert(result.Context.Rsp == initialRsp + sizeof(ulong),
            "Immediate stack arithmetic did not restore the guest stack pointer.");
    }),
    ("Execute AMD64 stack-relative MOV and LEA memory operands", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[]
        {
            0x48, 0xB8, 0x88, 0x77, 0x66, 0x55, 0x44, 0x33, 0x22, 0x11, // MOV RAX, imm64
            0x48, 0x89, 0x44, 0x24, 0x08, // MOV [RSP+8], RAX
            0x48, 0x8B, 0x4C, 0x24, 0x08, // MOV RCX, [RSP+8]
            0x48, 0x8D, 0x54, 0x24, 0x10, // LEA RDX, [RSP+16]
            0xC3
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - 64;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 8);
        Assert(result.Success && result.InstructionsExecuted == 5,
            "Stack-relative MOV/LEA should execute and return successfully.");
        Assert(result.Context.Rcx == 0x1122334455667788UL && result.Context.Rdx == initialRsp + 16,
            "MOV memory read or LEA effective address calculation returned an incorrect value.");
        Assert(memory.ReadUInt64(initialRsp + 8) == 0x1122334455667788UL,
            "MOV memory write did not update the guest stack slot.");
    }),
    ("Execute AMD64 LEAVE epilogue and restore saved frame pointer", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[]
        {
            0x55,                   // PUSH RBP
            0x48, 0x89, 0xE5,       // MOV RBP, RSP
            0x48, 0x83, 0xEC, 0x10,// SUB RSP, 16
            0xC9,                   // LEAVE
            0xC3                    // RET
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - 64;
        const ulong initialRbp = 0x1122334455667788;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp, Rbp = initialRbp }, 8);
        Assert(result.Success && result.InstructionsExecuted == 5,
            "The guest frame setup and LEAVE/RET epilogue should return successfully.");
        Assert(result.Context.Rbp == initialRbp && result.Context.Rsp == initialRsp + sizeof(ulong),
            "LEAVE did not restore the saved RBP and original guest stack position.");
    }),
    ("Decode AMD64 SIB scaled-index addressing", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var data = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-data");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(data + 16, BitConverter.GetBytes(0x8877665544332211UL));
        memory.Write(code, new byte[] { 0x48, 0xBA });
        memory.Write(code + 2, BitConverter.GetBytes(data));
        memory.Write(code + 10, new byte[] { 0x48, 0xB9 });
        memory.Write(code + 12, BitConverter.GetBytes(2UL));
        memory.Write(code + 20, new byte[]
        {
            0x48, 0x8B, 0x44, 0x8A, 0x08, // MOV RAX, [RDX + RCX*4 + 8]
            0xC3
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - 64;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 8);
        Assert(result.Success && result.InstructionsExecuted == 4 &&
               result.Context.Rax == 0x8877665544332211UL,
            "SIB scaled-index address calculation returned the wrong guest value.");
    }),
    ("Decode AMD64 RIP-relative memory operands", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[]
        {
            0x48, 0x8B, 0x05, 0x01, 0, 0, 0, // MOV RAX, [RIP+1]
            0xC3
        });
        memory.Write(code + 8, BitConverter.GetBytes(0x1020304050607080UL));
        var initialRsp = stack + GuestAddressSpace.PageSize - 64;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 4);
        Assert(result.Success && result.InstructionsExecuted == 2 &&
               result.Context.Rax == 0x1020304050607080UL,
            "RIP-relative addressing should load the value located after the RET instruction.");
    }),
    ("Execute AMD64 SIB scaled-index memory addressing", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[]
        {
            0x48, 0xB8, 0x02, 0, 0, 0, 0, 0, 0, 0, // MOV RAX, 2
            0x48, 0xBB, 0x88, 0x77, 0x66, 0x55, 0x44, 0x33, 0x22, 0x11, // MOV RBX, imm64
            0x48, 0x89, 0x5C, 0x84, 0x10, // MOV [RSP+RAX*4+16], RBX
            0x48, 0x8B, 0x4C, 0x84, 0x10, // MOV RCX, [RSP+RAX*4+16]
            0x48, 0x8D, 0x54, 0x84, 0x10, // LEA RDX, [RSP+RAX*4+16]
            0xC3
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - 128;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 8);
        var expectedAddress = initialRsp + 24;
        Assert(result.Success && result.InstructionsExecuted == 6,
            "AMD64 SIB-scaled MOV/LEA should execute and return successfully.");
        Assert(result.Context.Rcx == 0x1122334455667788UL && result.Context.Rdx == expectedAddress,
            "SIB scaled-index addressing produced an incorrect register or effective address.");
        Assert(memory.ReadUInt64(expectedAddress) == 0x1122334455667788UL,
            "SIB-scaled memory write did not update the expected guest address.");
    }),
    ("Calculate AMD64 64-bit sign and overflow flags", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[]
        {
            0x48, 0xB8, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x7F, // MOV RAX, INT64_MAX
            0x48, 0x83, 0xC0, 0x01, // ADD RAX, 1
            0xC3
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - sizeof(ulong);
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp, Rflags = 1UL << 10 }, 4);
        Assert(result.Success && result.Context.Rax == 0x8000000000000000UL,
            "64-bit addition should wrap into the sign bit.");
        Assert((result.Context.Rflags & (1UL << 7)) != 0 && (result.Context.Rflags & (1UL << 11)) != 0,
            "64-bit ADD should set SF and OF when INT64_MAX is incremented.");
        Assert((result.Context.Rflags & (1UL << 10)) != 0,
            "Arithmetic flag updates must preserve unrelated control flags.");
    }),
    ("Execute AMD64 32-bit MOV, ADD and conditional branch semantics", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[]
        {
            0xB8, 0xFF, 0xFF, 0xFF, 0xFF, // MOV EAX, 0xFFFFFFFF (zero extends RAX)
            0xBB, 0x01, 0, 0, 0,         // MOV EBX, 1
            0x48, 0x89, 0xC1,            // MOV RCX, RAX
            0x01, 0xD8,                  // ADD EAX, EBX
            0x74, 0x01,                  // JZ +1 (skip NOP)
            0x90,                        // NOP
            0xC3                         // RET
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - 64;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 8);
        Assert(result.Success && result.InstructionsExecuted == 6,
            "The 32-bit arithmetic and conditional branch sequence should return successfully.");
        Assert(result.Context.Rax == 0 && result.Context.Rcx == 0xFFFFFFFFUL,
            "32-bit writes must zero-extend while preserving the previous 64-bit register value.");
        Assert((result.Context.Rflags & (1UL << 6)) != 0,
            "32-bit ADD must set ZF when the result wraps to zero.");
    }),
    ("Evaluate signed AMD64 conditional branches", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[]
        {
            0xB8, 0x00, 0x00, 0x00, 0x80, // MOV EAX, 0x80000000
            0x81, 0xF8, 0x00, 0x00, 0x00, 0x00, // CMP EAX, 0
            0x78, 0x01, // JS +1 (skip NOP)
            0x90,
            0xC3
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - sizeof(ulong);
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 6);
        Assert(result.Success && result.InstructionsExecuted == 4,
            "JS should branch on the 32-bit sign flag and return successfully.");
        Assert((result.Context.Rflags & (1UL << 7)) != 0,
            "CMP EAX,0 should set SF for a negative signed value.");
    }),
    ("Execute AMD64 32-bit stack-relative memory operations", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[]
        {
            0xB8, 0xEF, 0xBE, 0xAD, 0xDE, // MOV EAX, 0xDEADBEEF
            0x89, 0x44, 0x24, 0x08,       // MOV [RSP+8], EAX
            0x8B, 0x4C, 0x24, 0x08,       // MOV ECX, [RSP+8]
            0xC3
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - 64;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 6);
        Assert(result.Success && result.InstructionsExecuted == 4 &&
               result.Context.Rax == 0xDEADBEEFUL && result.Context.Rcx == 0xDEADBEEFUL,
            "32-bit MOV register/memory operands did not preserve the expected zero-extended values.");
        Assert(memory.ReadUInt32(initialRsp + 8) == 0xDEADBEEFu,
            "32-bit MOV memory write did not update the guest stack slot.");
    }),
    ("Execute AMD64 indirect CALL through a guest register", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[] { 0x48, 0xB8 });
        memory.Write(code + 2, BitConverter.GetBytes(code + 13));
        memory.Write(code + 10, new byte[]
        {
            0xFF, 0xD0, // CALL RAX
            0xC3,       // Return from caller to thread sentinel
            0x90,       // Callee entry
            0xC3        // Return from callee
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - 64;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 8);
        Assert(result.Success && result.InstructionsExecuted == 5 &&
               result.Context.Rip == GuestThreadContext.ReturnSentinel &&
               result.Context.Rsp == initialRsp + sizeof(ulong),
            "Indirect CALL RAX and nested RET instructions did not restore the guest control flow.");
    }),
    ("Execute AMD64 64-bit ALU operations on guest memory", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[]
        {
            0x48, 0xB8, 0x0A, 0, 0, 0, 0, 0, 0, 0, // MOV RAX, 10
            0x48, 0x89, 0x44, 0x24, 0x08,          // MOV [RSP+8], RAX
            0x48, 0xBB, 0x02, 0, 0, 0, 0, 0, 0, 0, // MOV RBX, 2
            0x48, 0x83, 0x44, 0x24, 0x08, 0x05,    // ADD qword [RSP+8], 5
            0x48, 0x01, 0x5C, 0x24, 0x08,          // ADD [RSP+8], RBX
            0x48, 0x8B, 0x4C, 0x24, 0x08,          // MOV RCX, [RSP+8]
            0xC3
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - 64;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 10);
        Assert(result.Success && result.InstructionsExecuted == 7 && result.Context.Rcx == 17,
            "64-bit immediate and register ADD operations on guest memory should produce 17.");
        Assert(memory.ReadUInt64(initialRsp + 8) == 17,
            "64-bit memory ALU instructions did not write the expected guest memory value.");
    }),
    ("Execute AMD64 32-bit ALU operations on guest memory", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[]
        {
            0xB8, 0x0A, 0, 0, 0,       // MOV EAX, 10
            0x89, 0x44, 0x24, 0x08,    // MOV [RSP+8], EAX
            0xBB, 0x02, 0, 0, 0,       // MOV EBX, 2
            0x83, 0x44, 0x24, 0x08, 0x05, // ADD dword [RSP+8], 5
            0x01, 0x5C, 0x24, 0x08,    // ADD [RSP+8], EBX
            0x8B, 0x4C, 0x24, 0x08,    // MOV ECX, [RSP+8]
            0xC3
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - 64;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 10);
        Assert(result.Success && result.InstructionsExecuted == 7 && result.Context.Rcx == 17,
            "32-bit immediate and register ADD operations on guest memory should produce 17.");
        Assert(memory.ReadUInt32(initialRsp + 8) == 17,
            "32-bit memory ALU instructions did not write the expected guest memory value.");
    }),
    ("Execute AMD64 indirect JMP through a guest register", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[] { 0x48, 0xB8 });
        memory.Write(code + 2, BitConverter.GetBytes(code + 12));
        memory.Write(code + 10, new byte[] { 0xFF, 0xE0, 0xC3 }); // JMP RAX; target RET
        var initialRsp = stack + GuestAddressSpace.PageSize - 64;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 4);
        Assert(result.Success && result.InstructionsExecuted == 3 &&
               result.Context.Rip == GuestThreadContext.ReturnSentinel,
            "Indirect JMP RAX did not reach the mapped guest return instruction.");
    }),
    ("Execute AMD64 indirect PUSH through a guest register", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[]
        {
            0x48, 0xB8, 0x78, 0x56, 0x34, 0x12, 0, 0, 0, 0, // MOV RAX, 0x12345678
            0xFF, 0xF0,                                     // PUSH RAX (FF /6)
            0x58,                                           // POP RAX
            0xC3
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - 64;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 6);
        Assert(result.Success && result.InstructionsExecuted == 4 &&
               result.Context.Rax == 0x12345678UL &&
               result.Context.Rsp == initialRsp + sizeof(ulong),
            "Indirect PUSH/POP did not preserve the guest register and stack.");
    }),
    ("Execute AMD64 RET with an immediate stack adjustment", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[] { 0xC2, 0x08, 0x00 }); // RET 8
        var initialRsp = stack + GuestAddressSpace.PageSize - 64;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 1);
        Assert(result.Success && result.InstructionsExecuted == 1 &&
               result.Context.Rsp == initialRsp + 16,
            "RET imm16 did not pop the return address and apply the requested stack adjustment.");
    }),
    ("Execute AMD64 indirect CALL through a guest memory slot", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var data = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-data");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(data, BitConverter.GetBytes(code + 13));
        memory.Write(code, new byte[] { 0x48, 0xB8 });
        memory.Write(code + 2, BitConverter.GetBytes(data));
        memory.Write(code + 10, new byte[]
        {
            0xFF, 0x10, // CALL qword ptr [RAX]
            0xC3,       // Return from caller to thread sentinel
            0xC3        // Callee entry: RET
        });
        var initialRsp = stack + GuestAddressSpace.PageSize - 64;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp }, 6);
        Assert(result.Success && result.InstructionsExecuted == 4 &&
               result.Context.Rip == GuestThreadContext.ReturnSentinel &&
               result.Context.Rsp == initialRsp + sizeof(ulong),
            "Indirect CALL [RAX] did not load a guest target and restore the nested return stack.");
    }),
    ("Dispatch ARMY-owned guest services through the disposable PE pipeline", () =>
    {
        var memory = new GuestAddressSpace();
        var dispatcher = new GuestServiceDispatcher();
        Assert(dispatcher.Register(0x0000000140001000, call =>
            new GuestServiceResponse(call.GetArgument(0) + 7)),
            "The synthetic PE entry point should register as a guest service.");
        var result = new GuestPeExecutionPipeline().Execute(
            CreatePe32PlusFixture(), memory, new GuestImportResolver(),
            integerArguments: [35], maximumInstructions: 8, services: dispatcher);

        Assert(result.Success && result.Execution?.StopReason == GuestCpuRunStopReason.Returned,
            "The PE execution pipeline should dispatch the entry point and stop at the guest return sentinel.");
        Assert(result.Execution?.InstructionsExecuted == 1 && result.Execution.Context.Rax == 42,
            "The service handler should receive the Windows x64 first argument and return its value in RAX.");
        Assert(result.CleanupSucceeded && memory.AllocatedBytes == 0,
            "Service-dispatched execution must release its mapped image and guest stack.");
    }),
    ("Execute a guest PE import through an ARMY kernel service module end-to-end", () =>
    {
        var bytes = CreatePe32PlusFixtureWithDataSection();
        bytes[0x200] = 0xFF; bytes[0x201] = 0x15; // CALL qword ptr [RIP+disp32].
        BitConverter.GetBytes(0x0FFAu).CopyTo(bytes, 0x202); // IAT RVA 0x2000 from RIP 0x1006.
        bytes[0x206] = 0xC3; // RET to the guest thread sentinel.
        BitConverter.GetBytes(0x1100u).CopyTo(bytes, 0x110);
        BitConverter.GetBytes(40u).CopyTo(bytes, 0x114);
        BitConverter.GetBytes(0x1180u).CopyTo(bytes, 0x300);
        BitConverter.GetBytes(0x1140u).CopyTo(bytes, 0x30C);
        BitConverter.GetBytes(0x2000u).CopyTo(bytes, 0x310);
        BitConverter.GetBytes(0x1150u).CopyTo(bytes, 0x380);
        BitConverter.GetBytes(0UL).CopyTo(bytes, 0x388);
        System.Text.Encoding.ASCII.GetBytes("xboxkrnl.exe\0").CopyTo(bytes, 0x340);
        System.Text.Encoding.ASCII.GetBytes("KeQueryPerformanceCounter\0").CopyTo(bytes, 0x352);

        var memory = new GuestAddressSpace();
        var resolver = new GuestImportResolver();
        var dispatcher = new GuestServiceDispatcher();
        GuestServiceModule? serviceModuleOwner = null;
        var unloadWasBlocked = false;
        var serviceModule = GuestServiceModule.Load(memory, resolver, dispatcher, "xboxkrnl.exe",
        [
            new GuestServiceExportDefinition("KeQueryPerformanceCounter", 1,
                call =>
                {
                    unloadWasBlocked = !serviceModuleOwner!.Unload();
                    return new GuestServiceResponse(call.GetArgument(0) + 1);
                })
        ]);
        Assert(serviceModule.Success && serviceModule.Module is not null,
            "The ARMY-owned kernel service module should register before the game PE is loaded.");
        serviceModuleOwner = serviceModule.Module;

        var execution = new GuestPeExecutionPipeline().Execute(
            bytes, memory, resolver, integerArguments: [41], maximumInstructions: 8, services: dispatcher);
        Assert(execution.Success && execution.Execution is { InstructionsExecuted: 3 } executed &&
               executed.Context.Rax == 42,
            "The guest PE should call its imported kernel service through the IAT and return through the guest CPU.");
        Assert(unloadWasBlocked,
            "The kernel service module must remain pinned while the guest PE is executing its imported handler.");
        Assert(execution.CleanupSucceeded && memory.AllocatedBytes == GuestAddressSpace.PageSize,
            "The guest PE and thread stack should be released while the kernel service module remains mapped.");
        Assert(serviceModule.Module!.Unload() && memory.AllocatedBytes == 0,
            "The kernel service module should unload cleanly after the dependent PE run ends.");
    }),
    ("Run mapped AMD64 PE through the disposable execution pipeline", () =>
    {
        var memory = new GuestAddressSpace();
        var resolver = new GuestImportResolver();
        var result = new GuestPeExecutionPipeline().Execute(
            CreatePe32PlusFixture(), memory, resolver, maximumInstructions: 8);

        Assert(result.Success && result.Execution is not null &&
               result.Execution.InstructionsExecuted == 3,
            "The synthetic AMD64 PE should execute NOP/NOP/RET through the integrated pipeline.");
        Assert(result.CleanupSucceeded && memory.AllocatedBytes == 0,
            "The execution pipeline must release the mapped image and guest thread stack.");
        Assert(result.Errors.Count == 0,
            "The minimal no-import guest image should complete without setup errors.");
    }),
    ("Dispatch registered Windows x64 guest services with register and stack arguments", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var service = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-service");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");

        memory.Write(code, new byte[] { 0xFF, 0xD0, 0xC3 }); // CALL RAX; RET
        memory.Write(service, new byte[] { 0x0F, 0x0B }); // UD2 if dispatch is not installed.
        var initialRsp = stack + GuestAddressSpace.PageSize - 0x80;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.WriteUInt64(initialRsp + 0x20, 11); // Fifth argument at callee RSP+0x28.
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);
        memory.Protect(service, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var dispatcher = new GuestServiceDispatcher();
        Assert(dispatcher.Register(service, call =>
            new GuestServiceResponse(call.GetArgument(0) + call.GetArgument(1) + call.GetArgument(4))),
            "The guest service entry point should register.");
        Assert(!dispatcher.Register(service, _ => new GuestServiceResponse(0)),
            "A duplicate guest service entry point must be rejected.");

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext
            {
                Rip = code,
                Rsp = initialRsp,
                Rax = service,
                Rcx = 5,
                Rdx = 7
            },
            8,
            dispatcher);

        Assert(result.Success && result.InstructionsExecuted == 3 &&
               result.Context.Rax == 23,
            "The guest service should receive RCX/RDX and the fifth stack argument, then return RAX.");
        Assert(result.Context.Rip == GuestThreadContext.ReturnSentinel &&
               result.Context.Rsp == initialRsp + sizeof(ulong),
            "The guest service dispatch must pop the guest return address and preserve the caller stack.");
        Assert(dispatcher.Unregister(service) && dispatcher.RegisteredServiceCount == 0,
            "The guest service should unregister cleanly.");
    }),
    ("Publish guest service handlers as kernel exports and pin them while in use", () =>
    {
        var memory = new GuestAddressSpace();
        var resolver = new GuestImportResolver();
        var dispatcher = new GuestServiceDispatcher();
        var moduleResult = GuestServiceModule.Load(memory, resolver, dispatcher, "xboxkrnl.exe",
        [
            new GuestServiceExportDefinition("KeQueryPerformanceCounter", 1,
                call => new GuestServiceResponse(call.GetArgument(0) + 1))
        ]);
        Assert(moduleResult.Success && moduleResult.Module is not null,
            "The guest kernel service module should map and register its exports.");
        var module = moduleResult.Module!;

        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[] { 0xFF, 0xD0, 0xC3 });
        var initialRsp = stack + GuestAddressSpace.PageSize - 0x40;
        memory.WriteUInt64(initialRsp, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        Assert(resolver.TryResolve(
                new GuestImportRequest("xboxkrnl.exe", "KeQueryPerformanceCounter", null), out var entryPoint),
            "The guest kernel export should resolve through the import registry.");
        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = initialRsp, Rax = entryPoint, Rcx = 41 },
            8, dispatcher);
        Assert(result.Success && result.Context.Rax == 42 && result.InstructionsExecuted == 3,
            "The mapped kernel service should execute through the guest dispatcher.");

        Assert(resolver.TryAcquireModuleReferences(["xboxkrnl.exe"], out var lease) && lease is not null,
            "A dependent image should be able to pin the guest kernel module.");
        Assert(!module.Unload(),
            "A guest service module must not unload while a dependent reference is active.");
        lease!.Dispose();
        Assert(module.Unload() && !module.IsLoaded,
            "The guest service module should unload after the dependent lease is released.");
        Assert(!resolver.TryResolve(
                new GuestImportRequest("xboxkrnl.exe", "KeQueryPerformanceCounter", null), out _) &&
               dispatcher.RegisteredServiceCount == 0,
            "Unloading the service module must remove exports and dispatch handlers.");
        Assert(memory.Free(code) && memory.Free(stack) && memory.AllocatedBytes == 0,
            "The service module, code and stack allocations should all be released.");
    }),
    ("Run guest instructions until the thread return sentinel", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        memory.Write(code, new byte[] { 0x90, 0x48, 0xB8, 0x78, 0x56, 0x34, 0x12, 0x00, 0x00, 0x00, 0x00, 0xC3 });
        memory.WriteUInt64(stack, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);

        var result = new GuestCpuInterpreter().Run(memory,
            new GuestCpuContext { Rip = code, Rsp = stack }, 3);
        Assert(result.Success && result.StopReason == GuestCpuRunStopReason.Returned &&
               result.InstructionsExecuted == 3 && result.Context.Rax == 0x12345678 &&
               result.Context.Rip == GuestThreadContext.ReturnSentinel,
            "The bounded runner should execute NOP, MOV and RET, then stop at the guest return sentinel.");
    }),
    ("Stop guest CPU execution at its instruction budget", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        memory.Write(code, new byte[] { 0x90, 0x90, 0x90, 0xC3 });
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);
        var initial = new GuestCpuContext { Rip = code, Rax = 0x55 };
        var result = new GuestCpuInterpreter().Run(memory, initial, 2);
        Assert(result.StopReason == GuestCpuRunStopReason.InstructionLimitReached &&
               result.InstructionsExecuted == 2 && result.Context.Rip == code + 2 &&
               result.Context.Rax == 0x55,
            "The runner must stop exactly at the configured instruction budget.");
        var invalidBudget = false;
        try { _ = new GuestCpuInterpreter().Run(memory, initial, 0); }
        catch (ArgumentOutOfRangeException) { invalidBudget = true; }
        Assert(invalidBudget, "A zero instruction budget must be rejected.");
    }),
    ("Execute a bounded AMD64 guest instruction sequence", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        var stack = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-stack");
        var instructions = new byte[11];
        instructions[0] = 0x48; instructions[1] = 0xB8; // MOV RAX, imm64
        BitConverter.GetBytes(0x123456789ABCDEF0UL).CopyTo(instructions, 2);
        instructions[10] = 0xC3; // RET
        memory.Write(code, instructions);
        memory.WriteUInt64(stack, GuestThreadContext.ReturnSentinel);
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);
        var cpu = new GuestCpuContext { Rip = code, Rsp = stack };
        var interpreter = new GuestCpuInterpreter();
        var move = interpreter.Step(memory, cpu);
        Assert(move.Success && move.BytesExecuted == 10 && move.Context.Rax == 0x123456789ABCDEF0UL &&
               move.Context.Rip == code + 10,
            "MOV RAX, imm64 should update the guest register and instruction pointer.");
        var ret = interpreter.Step(memory, move.Context);
        Assert(ret.Success && ret.Returned && ret.Context.Rip == GuestThreadContext.ReturnSentinel &&
               ret.Context.Rsp == stack + sizeof(ulong),
            "RET should consume the guest return address and recognize the thread sentinel.");
    }),
    ("Reject unsupported AMD64 instructions without changing guest state", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize,
            GuestMemoryAccess.Read | GuestMemoryAccess.Write, "guest-code");
        memory.Write(code, new byte[] { 0x0F, 0x0B }); // UD2 is intentionally unsupported.
        memory.Protect(code, GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);
        var cpu = new GuestCpuContext { Rip = code, Rax = 0x55 };
        var result = new GuestCpuInterpreter().Step(memory, cpu);
        Assert(!result.Success && result.BytesExecuted == 0 && result.Context == cpu &&
               result.Error?.Contains("Unsupported", StringComparison.Ordinal) == true,
            "Unsupported instructions must fail closed without mutating CPU state.");
    }),
    ("Create a Windows x64 guest thread context and stack", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute, "guest-code");
        using (var thread = GuestThreadContext.Create(memory, code,
            new ulong[] { 11, 22, 33, 44, 55, 66 }))
        {
            var cpu = thread.Cpu;
            Assert(cpu.Rip == code, "Guest RIP must point to the executable entry point.");
            Assert(cpu.Rcx == 11 && cpu.Rdx == 22 && cpu.R8 == 33 && cpu.R9 == 44,
                "The first four Windows x64 integer arguments must use RCX, RDX, R8 and R9.");
            Assert(cpu.Rsp % 16 == 8, "The initial Windows x64 guest RSP must be 8 modulo 16.");
            Assert(memory.ReadUInt64(cpu.Rsp) == GuestThreadContext.ReturnSentinel,
                "The guest stack must contain the reserved return sentinel.");
            Assert(memory.ReadUInt64(cpu.Rsp + 8) == 0 &&
                   memory.ReadUInt64(cpu.Rsp + 16) == 0 &&
                   memory.ReadUInt64(cpu.Rsp + 24) == 0 &&
                   memory.ReadUInt64(cpu.Rsp + 32) == 0,
                "The Windows x64 32-byte shadow space must be initialized.");
            Assert(memory.ReadUInt64(cpu.Rsp + 40) == 55 &&
                   memory.ReadUInt64(cpu.Rsp + 48) == 66,
                "Arguments after the fourth must be placed on the guest stack.");
            Assert(cpu.Rflags == 0x202, "The initial guest flags must use the documented baseline.");
            Assert(memory.IsAccessible(thread.StackBase, thread.StackSize, GuestMemoryAccess.Read | GuestMemoryAccess.Write),
                "The guest stack must be readable and writable.");
        }
        Assert(memory.AllocatedBytes == GuestAddressSpace.PageSize,
            "Disposing the guest thread must release its stack without freeing guest code.");
    }),
    ("Reject guest thread bootstrap at a non-executable entry point", () =>
    {
        var memory = new GuestAddressSpace();
        var data = memory.Allocate(GuestAddressSpace.PageSize);
        var rejected = false;
        try { using var _ = GuestThreadContext.Create(memory, data); }
        catch (InvalidOperationException) { rejected = true; }
        Assert(rejected && memory.AllocatedBytes == GuestAddressSpace.PageSize,
            "A non-executable entry point must be rejected without allocating a stack.");
    }),
    ("Reject oversized guest thread argument lists", () =>
    {
        var memory = new GuestAddressSpace();
        var code = memory.Allocate(GuestAddressSpace.PageSize, GuestMemoryAccess.Read | GuestMemoryAccess.Execute);
        var rejected = false;
        try { using var _ = GuestThreadContext.Create(memory, code, Enumerable.Repeat(1UL, GuestThreadContext.MaximumIntegerArguments + 1).ToArray()); }
        catch (ArgumentOutOfRangeException) { rejected = true; }
        Assert(rejected && memory.AllocatedBytes == GuestAddressSpace.PageSize,
            "Oversized argument lists must be rejected before stack allocation.");
    }),
    ("Toggle camera perspective with F7 without a third-party runtime", () =>
    {
        var camera = new ArmyCameraController();
        Assert(camera.Perspective == CameraPerspective.ThirdPerson, "Camera should default to third-person.");
        Assert(camera.HandleKey(ConsoleKey.F7), "F7 should be consumed by the camera controller.");
        Assert(camera.Perspective == CameraPerspective.FirstPerson, "F7 should switch to first-person.");
        Assert(!camera.HandleKey(ConsoleKey.F6), "Unrelated keys must not be consumed.");
        Assert(camera.HandleKey(ConsoleKey.F7) && camera.Perspective == CameraPerspective.ThirdPerson,
            "The second F7 press should return to third-person.");
    }),
    ("Clamp camera FOV to the supported range", () =>
    {
        var camera = new ArmyCameraController();
        camera.SetHorizontalFov(40f);
        Assert(camera.HorizontalFovDegrees == ArmyCameraController.MinimumHorizontalFov,
            "FOV below the supported range should clamp to the minimum.");
        camera.SetHorizontalFov(140f);
        Assert(camera.HorizontalFovDegrees == ArmyCameraController.MaximumHorizontalFov,
            "FOV above the supported range should clamp to the maximum.");
    }),
    ("Build finite first-person and third-person view matrices", () =>
    {
        var camera = new ArmyCameraController();
        var position = new System.Numerics.Vector3(0f, 0f, 0f);
        var forward = new System.Numerics.Vector3(0f, 0f, -1f);
        var up = System.Numerics.Vector3.UnitY;
        var thirdPerson = camera.CreateViewMatrix(position, forward, up);
        camera.SetPerspective(CameraPerspective.FirstPerson);
        var firstPerson = camera.CreateViewMatrix(position, forward, up);
        Assert(IsFinite(thirdPerson) && IsFinite(firstPerson), "Camera view matrices must contain only finite values.");
        Assert(thirdPerson != firstPerson, "The two perspectives should produce different view matrices.");
    }),
    ("Build a valid projection matrix from horizontal FOV", () =>
    {
        var camera = new ArmyCameraController(horizontalFovDegrees: 90f);
        var projection = camera.CreateProjectionMatrix(16f / 9f);
        Assert(IsFinite(projection), "Projection matrix must contain only finite values.");
        var threw = false;
        try { _ = camera.CreateProjectionMatrix(0f); }
        catch (ArgumentOutOfRangeException) { threw = true; }
        Assert(threw, "Invalid aspect ratios must be rejected.");
    }),
    ("Inspect Xbox GDK package manifests without executing game files", () =>
    {
        using var temp = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(temp.Path, "gameos.xvd"), "XVD-placeholder");
        File.WriteAllText(Path.Combine(temp.Path, "MicrosoftGame.Config"), "<Game xmlns=\"urn:test\"><TitleId>1234</TitleId></Game>");
        File.WriteAllText(Path.Combine(temp.Path, "AppxManifest.xml"),
            "<Package xmlns=\"urn:test\"><Identity Name=\"Example.Game\" ProcessorArchitecture=\"x64\"/><Applications><Application Id=\"Game\" Executable=\"game.exe\" EntryPoint=\"Windows.FullTrustApplication\"/></Applications></Package>");
        File.WriteAllText(Path.Combine(temp.Path, "game_scarlett_master"), "not-an-executable");

        var report = new XboxPackageLayoutInspector().Inspect(temp.Path);
        Assert(report.LooksLikeXboxGdkPackage, "Xbox package markers should be detected.");
        Assert(report.HasGameOsXvd && report.HasMicrosoftGameConfig && report.HasAppxManifest,
            "The XVD and both manifest files should be detected.");
        Assert(report.PackageName == "Example.Game" && report.ProcessorArchitecture == "x64",
            "Appx identity metadata should be extracted.");
        Assert(report.Applications.Count == 1 && report.Applications[0].Executable == "game.exe",
            "Application launch metadata should be extracted.");
        Assert(report.ExecutableCandidates.Count == 0,
            "A filename without an MZ header must not be reported as a PE executable.");
        Assert(report.Warnings.Any(w => w.Contains("not mounted", StringComparison.OrdinalIgnoreCase)),
            "The report must clearly state that XVD contents were not inspected.");
    }),
    ("Reject unsafe Xbox package XML declarations", () =>
    {
        using var temp = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(temp.Path, "AppxManifest.xml"),
            "<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///secret\">]><Package>&e;</Package>");
        var report = new XboxPackageLayoutInspector().Inspect(temp.Path);
        Assert(report.HasAppxManifest, "The manifest should still be detected.");
        Assert(report.Warnings.Any(w => w.Contains("could not be safely parsed", StringComparison.OrdinalIgnoreCase)),
            "DTD and external entity declarations must be rejected.");
    }),
    ("Inspect XVD header metadata without decrypting or mounting", () =>
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "gameos.xvd");
        var image = new byte[0x4000];
        System.Text.Encoding.ASCII.GetBytes("MSFT-XVD").CopyTo(image, 0x200);
        BitConverter.GetBytes(1u).CopyTo(image, 0x208);
        BitConverter.GetBytes(3u).CopyTo(image, 0x20C);
        BitConverter.GetBytes(123456789L).CopyTo(image, 0x210);
        BitConverter.GetBytes(0x100000UL).CopyTo(image, 0x218);
        Guid.NewGuid().ToByteArray().CopyTo(image, 0x220);
        Guid.NewGuid().ToByteArray().CopyTo(image, 0x230);
        Enumerable.Range(0, 32).Select(i => (byte)i).ToArray().CopyTo(image, 0x240);
        BitConverter.GetBytes(1u).CopyTo(image, 0x280);
        BitConverter.GetBytes(2u).CopyTo(image, 0x284);
        BitConverter.GetBytes(0xAA000u).CopyTo(image, 0x298);
        File.WriteAllBytes(path, image);

        var report = new XvdHeaderInspector().Inspect(path);
        Assert(report.IsRecognized, "A valid MSFT-XVD header should be recognized.");
        Assert(report.FormatVersion == 3 && report.VirtualDriveSize == 0x100000UL,
            "The XVD version and virtual drive size should be decoded.");
        Assert(report.XvdType == 1 && report.ContentType == 2 && report.BlockSize == 0xAA000,
            "The XVD type, content type and block size should be decoded.");
        Assert(report.ContentId is not null && report.UserId is not null && report.TopHashSha256?.Length == 64,
            "The content identifiers and top hash should be exposed as metadata.");
        Assert(report.Errors.Count == 0, "A valid fixture should not report errors.");
    }),
    ("Reject files without the XVD magic", () =>
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "not-xvd.bin");
        File.WriteAllBytes(path, new byte[0x4000]);
        var report = new XvdHeaderInspector().Inspect(path);
        Assert(!report.IsRecognized && report.Errors.Count > 0,
            "A file without MSFT-XVD magic must be rejected.");
    }),
};

var failures = new List<string>();
foreach (var check in checks)
{
    try
    {
        check.Run();
        Console.WriteLine("[PASS] " + check.Name);
    }
    catch (Exception ex)
    {
        failures.Add(check.Name + ": " + ex.Message);
        Console.WriteLine("[FAIL] " + check.Name + " — " + ex.Message);
    }
}

Console.WriteLine($"ARMY Core smoke tests: {checks.Count - failures.Count}/{checks.Count} passed.");
if (failures.Count > 0) Environment.ExitCode = 1;

static byte[] CreatePe32PlusFixtureWithDataSection()
{
    var image = new byte[0x600];
    CreatePe32PlusFixture().CopyTo(image, 0);
    BitConverter.GetBytes((ushort)2).CopyTo(image, 0x86);
    BitConverter.GetBytes(0x3000u).CopyTo(image, 0xD0);
    System.Text.Encoding.ASCII.GetBytes(".data").CopyTo(image, 0x1B0);
    BitConverter.GetBytes(0x100u).CopyTo(image, 0x1B8);
    BitConverter.GetBytes(0x2000u).CopyTo(image, 0x1BC);
    BitConverter.GetBytes(0x200u).CopyTo(image, 0x1C0);
    BitConverter.GetBytes(0x400u).CopyTo(image, 0x1C4);
    BitConverter.GetBytes(0xC0000040u).CopyTo(image, 0x1D4);
    return image;
}

static byte[] CreatePe32PlusFixture(uint sectionCharacteristics = 0x60000020)
{
    var image = new byte[0x400];
    image[0] = (byte)'M'; image[1] = (byte)'Z';
    BitConverter.GetBytes(0x80).CopyTo(image, 0x3C);
    BitConverter.GetBytes(0x00004550u).CopyTo(image, 0x80);
    BitConverter.GetBytes((ushort)0x8664).CopyTo(image, 0x84);
    BitConverter.GetBytes((ushort)1).CopyTo(image, 0x86);
    BitConverter.GetBytes((ushort)0xF0).CopyTo(image, 0x94);
    BitConverter.GetBytes((ushort)0x20B).CopyTo(image, 0x98);
    BitConverter.GetBytes(0x1000u).CopyTo(image, 0xA8);
    BitConverter.GetBytes(0x0000000140000000UL).CopyTo(image, 0xB0);
    BitConverter.GetBytes(0x1000u).CopyTo(image, 0xB8);
    BitConverter.GetBytes(0x200u).CopyTo(image, 0xBC);
    BitConverter.GetBytes(0x2000u).CopyTo(image, 0xD0);
    BitConverter.GetBytes(0x200u).CopyTo(image, 0xD4);
    BitConverter.GetBytes(16u).CopyTo(image, 0x104);
    System.Text.Encoding.ASCII.GetBytes(".text").CopyTo(image, 0x188);
    BitConverter.GetBytes(0x10u).CopyTo(image, 0x190);
    BitConverter.GetBytes(0x1000u).CopyTo(image, 0x194);
    BitConverter.GetBytes(0x200u).CopyTo(image, 0x198);
    BitConverter.GetBytes(0x200u).CopyTo(image, 0x19C);
    BitConverter.GetBytes(sectionCharacteristics).CopyTo(image, 0x1AC);
    image[0x200] = 0x90; image[0x201] = 0x90; image[0x202] = 0xC3;
    return image;
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static bool IsFinite(System.Numerics.Matrix4x4 value) =>
    float.IsFinite(value.M11) && float.IsFinite(value.M12) && float.IsFinite(value.M13) && float.IsFinite(value.M14) &&
    float.IsFinite(value.M21) && float.IsFinite(value.M22) && float.IsFinite(value.M23) && float.IsFinite(value.M24) &&
    float.IsFinite(value.M31) && float.IsFinite(value.M32) && float.IsFinite(value.M33) && float.IsFinite(value.M34) &&
    float.IsFinite(value.M41) && float.IsFinite(value.M42) && float.IsFinite(value.M43) && float.IsFinite(value.M44);

sealed class TemporaryDirectory : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "army-core-test-" + Guid.NewGuid().ToString("N"));
    public TemporaryDirectory() => Directory.CreateDirectory(Path);
    public void Dispose()
    {
        try { if (Directory.Exists(Path)) Directory.Delete(Path, true); }
        catch { }
    }
}
