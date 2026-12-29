# ARMY Engine

## Русский

ARMY Engine развивается отдельно от интерфейса лаунчера. Цель — постепенно превратить ARMY из оболочки запуска в модульную платформу совместимости, не ломая текущую рабочую сборку.

### Архитектура

- **Implemented Core services:** safe game-installation inspection and backend preflight. The default registry contains only ARMY Native, which deliberately refuses launch until its loader, CPU, platform services and renderer are complete. No third-party compatibility backend is registered or downloaded.

- **ARMY Host** — окно, настройки, профили, диагностика, процессы и управление сессией.
- **ARMY Core** — контракты runtime-backend, preflight-проверки, управление компонентами и единая модель возможностей.
- **Compatibility Backends** — интерфейсный слой для будущих реализаций; сторонние backend-адаптеры удалены из текущей сборки.
- **ARMY Native GPU bootstrap (implemented first slice):** native C++ module enumerates DXGI hardware adapters, creates D3D12 devices and DIRECT queues, allocates DEFAULT/UPLOAD/READBACK buffers, maps upload buffers, submits command lists and synchronizes with fences, and executes an off-screen RGBA8 clear/copy/readback test through a versioned C ABI. Windows CI builds and smoke-tests this foundation (using WARP when available). This is not yet a game renderer or compatibility runtime.
- **Graphics Layer (in progress)** — Direct3D 12 device lifecycle, guest GPU resource model, command translation, shader pipeline and optional upscaler integrations.
- **Shader Pipeline** — подготовка, кэширование и проверка шейдеров.
- **ARMY Native** — единственный зарегистрированный backend; статус Planned, запуск закрыт до прохождения тестов совместимости.

### Guest GPU command stream (first protocol slice)

- **Implemented:** an original, managed guest-command validation layer with bounded command counts, per-buffer and aggregate GPU-memory budgets, a live-resource cap, null-entry rejection, resource-handle lifetime checks, explicit resource-state transitions, bounded buffer copies, dispatch-dimension checks and render-target validation.
- **Not implemented:** Xbox GPU packet decoding, translation of guest commands into D3D12 commands, guest virtual-memory mapping, full texture/format coverage, shader ISA translation, presentation/swapchain integration or game compatibility.
- The validator is a safety boundary for future command translation; it does not submit the validated stream to the GPU.

### PE export inspection and guest module linking (experimental)

- **Implemented:** a bounded AMD64 PE32+ export inspector reads named and ordinal exports without loading host DLLs. A mapped-image registrar exposes only executable guest addresses inside a live mapped image; ordinal-only exports are supported and forwarded exports are validated but not followed. `GuestPeModuleLoader` maps the image, registers its exports, binds its imports against already registered guest modules, and owns unload cleanup; failed import resolution rolls back the registration and image. It pins imported guest modules for the lifetime of dependent images, refuses to unload a module while dependents remain, and releases those pins during unload. It does not execute DllMain, TLS callbacks, or module entry points. Smoke tests cover named/ordinal lookup, malformed tables, forwarders, dependency pinning, rollback and unload cleanup.
- **Not implemented:** forwarded-export resolution, API-set contracts, delay-load imports, module initialization order, TLS callbacks or complete Windows/Xbox loader semantics.

### AMD64 guest CPU execution (experimental foundation)

- **Integrated pipeline:** `GuestPeExecutionPipeline` connects PE mapping, import inspection/binding, Windows x64 thread setup, bounded CPU execution and optional `GuestServiceDispatcher`, then releases the mapped image and guest stack while preserving pre-existing guest allocations. A dispatched service can return through the guest caller's stack and terminate at the thread sentinel. Imported guest modules are reference-pinned for the entire execution and released only after the dependent image is unmapped. The smoke test uses synthetic PE fixtures only.

- **Implemented:** a fail-closed interpreter for a bounded subset of 32/64-bit MOV, stack-relative/SIB/displacement/RIP-relative MOV and LEA, register and bounded memory-operand ADD/SUB/OR/AND/XOR/CMP/TEST, selected immediate arithmetic on registers and memory, PUSH/POP (including immediate pushes), LEAVE, all short/near Jcc conditions, relative and indirect CALL/JMP, indirect PUSH, and RET/RET imm16. 32-bit register writes zero-extend. The run loop stops on the guest return sentinel, first unsupported/faulting instruction, or instruction budget (maximum 1,000,000). Arithmetic memory operands, byte/word operations and most of AMD64 remain unsupported.
- **Not implemented:** a complete x64 ISA, arbitrary memory-operand ALU encodings, byte/word operations, SIMD/FPU, exceptions, interrupts, syscalls, thread scheduling or execution of the target game. This is a deterministic interpreter test foundation, not a usable game CPU.

### Guest platform-service dispatch (first ABI slice)

- **Implemented:** `GuestServiceDispatcher` intercepts explicitly registered executable guest entry points, reads Windows x64 integer arguments from RCX/RDX/R8/R9 and the caller stack, invokes an ARMY-owned handler, returns its value in RAX, and restores the guest return address/stack. Without a registered handler, the guest instruction stream continues through the normal fail-closed decoder. `GuestServiceModule` publishes UD2-backed executable stubs as named/ordinal guest exports and keeps them pinned while dependent modules are loaded.
- **Not implemented:** a complete Windows or Xbox API surface, syscall/interrupt emulation, asynchronous I/O, synchronization primitives, or real GTA VI platform services. The dispatcher is a controlled extension point, not a drop-in Windows kernel.


### AMD PM4 packet framing (experimental parser slice)

- **Implemented:** bounded structural decoding of Type-0, Type-2 and Type-3 packet framing, with payload-length checks, stream-size limits and rejection of reserved Type-1 packets.
- **Not implemented:** Xbox-specific packet semantics, register maps, guest GPU virtual addresses, memory mapping, shader ISA translation or D3D12 command submission. The parser must not be treated as an Xbox command processor.

### Реальное копирование диапазона GPU-буфера

Native D3D12 API теперь умеет копировать заданный диапазон из UPLOAD/DEFAULT буфера в DEFAULT-буфер, выставлять необходимые переходы состояний, копировать результат в READBACK и проверять FNV-1a checksum. При тайм-ауте GPU-ресурсы удерживаются до завершения fence. Managed smoke test проверяет смещения источника/назначения и байты результата. Это реальная операция D3D12 над host GPU-ресурсами, но пока не выполнение Xbox PM4-пакетов.

### Реальное выполнение нормализованных команд буферов

Managed-исполнитель D3D12 принимает проверенный план преобразования и отправляет поддерживаемую часть команд в native backend: создаёт буферы, загружает тестовые данные через staging-ресурс, выполняет барьеры состояний, копирует заданные диапазоны, читает результат обратно и сверяет checksum, затем освобождает ресурсы. Полный путь проверяется Windows/WARP smoke test. Dispatch и draw исполнитель пока явно отклоняет: ещё нет представления guest-шейдеров, дескрипторов, вершинных данных и render-target bindings. Декодирование Xbox PM4 payload и совместимость с GTA VI не реализованы.

### Текущая граница backend

- Host проверяет выбранную папку игры и формирует preflight-отчёт; установка стороннего compatibility runtime удалена.
- Core выбирает зарегистрированный backend. В текущей сборке зарегистрирован только ARMY Native.
- ARMY Native намеренно отклоняет запуск игры, пока loader, CPU, системные сервисы и renderer не готовы.
- Host отвечает за окно, настройки, диагностику и жизненный цикл собственных процессов ARMY; сторонний runtime не скачивается, не запускается и не маскируется.

### Этапы

1. Зафиксировать границы модулей и проверяемые контракты.
2. Подтвердить точный формат и архитектуру целевой сборки игры, не включая игровые бинарники в репозиторий.
3. Развивать собственные guest loader, CPU/ABI и Xbox service layer; неизвестные системные импорты не подменять фиктивным успехом.
4. Развивать оригинальный GPU pipeline: ресурсы, состояния, очереди, shader translation и presentation.
5. Подключить input, audio, storage и синхронизацию через тестируемые интерфейсы.
6. Запускать игру только после сквозных loader/CPU/services/GPU интеграционных тестов. До этого ARMY Native остаётся закрытым для запуска.

### Правила достоверности

- Запланированный модуль не выдаётся за реализованный.
- Наличие DLL не означает, что игра поддерживает соответствующую функцию.
- FPS и совместимость подтверждаются только реальными тестами.
- Основные зависимости отделены от необязательных графических дополнений.

### Лицензии и происхождение

Сторонний compatibility runtime не включается, не загружается и не запускается текущей сборкой ARMY. Исторические сведения о лицензиях и происхождении ранее рассматривавшихся компонентов сохраняются в LICENSES.txt. Собственные реализации должны иметь прослеживаемое происхождение и не копировать код без проверки лицензии.

## English

ARMY Engine is developed separately from the launcher UI. The goal is to evolve ARMY from a launcher into a modular compatibility platform without destabilizing the current working build.

### Architecture

- **Implemented Core services:** safe game-installation inspection and backend preflight. The default registry contains only the non-launchable ARMY Native backend; no third-party runtime adapter is included.

- **ARMY Host** — UI, settings, profiles, diagnostics, process and session management.
- **ARMY Core** — runtime backend contracts, preflight checks, component management and a shared capability model.
- **Compatibility Backends** — extension point for future implementations; no third-party adapter is shipped in the current build.
- **Graphics Layer** — Direct3D 12, GPU resource management, graphics pipeline and upscaler integrations.
- **Shader Pipeline** — shader preparation, caching and validation.
- **ARMY Native GPU bootstrap (first implemented slice):** a native C++ module enumerates DXGI hardware adapters and probes Direct3D 12 device creation through a versioned C ABI. Windows CI builds and smoke-tests the ABI. This is host-GPU initialization only, not a game renderer or compatibility runtime.
- **Graphics Layer (in progress)** — Direct3D 12 device lifecycle, guest GPU resources, command translation, shader pipeline and optional upscaler integrations.
- **ARMY Native** — the target in-house compatibility implementation. It is not launchable and must not be presented as a working backend until it passes compatibility tests.

### Guest GPU command stream (first protocol slice)

- **Implemented:** an original managed validator for a bounded guest command stream. It tracks resource IDs and lifetimes, validates resource-state transitions and copy ranges, and checks dispatch and draw bounds.
- **Not implemented:** Xbox GPU packet decoding, guest-to-D3D12 command translation, guest virtual-memory mapping, complete texture/format support, shader ISA translation, presentation/swapchain integration or game compatibility.
- This is a validation boundary for future translation, not a game command processor.

### AMD PM4 packet framing (experimental parser slice)

- **Implemented:** bounded structural decoding of Type-0, Type-2 and Type-3 packet framing, including payload-length and stream-size checks and rejection of reserved Type-1 packets.
- **Not implemented:** Xbox-specific packet semantics, register maps, guest GPU virtual addresses, memory mapping, shader ISA translation or D3D12 command submission. This is not an Xbox command processor.

### Native GPU buffer-region copy

The native D3D12 API can now copy a selected range from an UPLOAD/DEFAULT buffer into a DEFAULT buffer, issue the required resource-state transitions, copy the result into READBACK memory and verify its FNV-1a checksum. GPU resources are retained across a timed-out fence until completion. The managed smoke test checks source/destination offsets and the returned bytes. This is a real host D3D12 operation, not Xbox PM4 packet execution.

### Native execution of normalized buffer commands

The managed D3D12 guest-command executor now consumes a validated translation plan and submits its supported buffer subset to the native D3D12 backend: create buffers, upload deterministic initial data through a staging resource, submit tracked resource barriers, copy bounded regions, read back and verify checksums, then destroy resources. The Windows/WARP smoke test runs this full path. Dispatch and draw remain explicitly rejected by this executor until guest shader, descriptor, vertex and render-target bindings are represented. Xbox PM4 payload decoding and GTA VI compatibility are not implemented.

### Current backend boundary

- The host inspects the selected game folder and produces a preflight report; third-party compatibility-runtime installation has been removed.
- Core selects a registered backend. The current build registers ARMY Native only.
- ARMY Native deliberately refuses game launch until its loader, CPU, platform services and renderer are complete.
- The host owns the ARMY window, settings, diagnostics and ARMY process lifecycle; no third-party runtime is downloaded, launched or concealed.

### Stages

1. Define module boundaries and testable contracts.
2. Confirm the exact target game build format and architecture without committing game binaries.
3. Develop the original guest loader, CPU/ABI and Xbox service layer; never fake success for unknown system imports.
4. Develop the original GPU pipeline: resources, states, queues, shader translation and presentation.
5. Integrate input, audio, storage and synchronization behind testable interfaces.
6. Enable game launch only after end-to-end loader/CPU/services/GPU integration tests pass. Until then, ARMY Native remains non-launchable.

### Accuracy rules

- Planned modules must not be presented as implemented.
- A DLL being present does not mean the game supports that feature.
- FPS and compatibility claims require real tests.
- Required dependencies are kept separate from optional graphics integrations.

### Licensing and provenance

No third-party compatibility runtime is bundled, downloaded, or launched by the current ARMY build. Historical license and provenance notes for previously evaluated components remain in LICENSES.txt. Original implementations must have traceable provenance and must not copy code without a license review.
