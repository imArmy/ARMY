# ARMY Engine

## Русский

ARMY Engine развивается отдельно от интерфейса лаунчера. Цель — постепенно превратить ARMY из оболочки запуска в модульную платформу совместимости, не ломая текущую рабочую сборку.

### Архитектура

- **Implemented Core services:** safe game-installation inspection, backend preflight, backend-owned process specifications, and launch plans that keep backend executable paths and CLI arguments out of the WPF host. The Vodka adapter validates both runtime executables before producing a launch spec; ARMY Native remains explicitly planned.

- **ARMY Host** — окно, настройки, профили, диагностика, процессы и управление сессией.
- **ARMY Core** — контракты runtime-backend, preflight-проверки, управление компонентами и единая модель возможностей.
- **Compatibility Backends** — отдельные реализации совместимости. На первом этапе используется адаптер к Vodka Continued.
- **ARMY Native GPU bootstrap (implemented first slice):** native C++ module enumerates DXGI hardware adapters, creates D3D12 devices and DIRECT queues, allocates DEFAULT/UPLOAD/READBACK buffers, maps upload buffers, submits command lists and synchronizes with fences, and executes an off-screen RGBA8 clear/copy/readback test through a versioned C ABI. Windows CI builds and smoke-tests this foundation (using WARP when available). This is not yet a game renderer or compatibility runtime.\n- **Graphics Layer (in progress)** — Direct3D 12 device lifecycle, guest GPU resource model, command translation, shader pipeline and optional upscaler integrations.
- **Shader Pipeline** — подготовка, кэширование и проверка шейдеров.
- **ARMY Native** — целевая собственная реализация. Она не считается готовой и не должна отображаться как рабочий backend, пока не пройдёт тесты совместимости.

### Guest GPU command stream (first protocol slice)

- **Implemented:** an original, managed guest-command validation layer with bounded command counts and allocation sizes, resource-handle lifetime checks, explicit resource-state transitions, bounded buffer copies, dispatch-dimension checks and render-target validation.
- **Not implemented:** Xbox GPU packet decoding, translation of guest commands into D3D12 commands, guest virtual-memory mapping, full texture/format coverage, shader ISA translation, presentation/swapchain integration or game compatibility.
- The validator is a safety boundary for future command translation; it does not submit the validated stream to the GPU.

### AMD PM4 packet framing (experimental parser slice)

- **Implemented:** bounded structural decoding of Type-0, Type-2 and Type-3 packet framing, with payload-length checks, stream-size limits and rejection of reserved Type-1 packets.
- **Not implemented:** Xbox-specific packet semantics, register maps, guest GPU virtual addresses, memory mapping, shader ISA translation or D3D12 command submission. The parser must not be treated as an Xbox command processor.

### Каталог PM4 opcode (экспериментально)

Парсер дополнительно помечает небольшой набор распространённых AMD PM4 opcode (NOP, DISPATCH, DRAW, SET_CONTEXT_REG, SET_SH_REG, INDIRECT_BUFFER и синхронизацию). Неизвестные opcode остаются неизвестными; каталог не декодирует payload и не утверждает совместимость с конкретной Xbox-прошивкой или поколением GPU. Для Type-2 проверяются зарезервированные биты заголовка.

### План преобразования guest-команд в D3D12

Введён первый нормализованный мост: валидированные команды ARMY (создание/удаление буфера, барьеры состояний, копирование, dispatch и draw) преобразуются в типизированный план операций D3D12. Состояния Common, CopySource, CopyDestination, ShaderRead, UnorderedAccess и RenderTarget сопоставляются с флагами D3D12. Это пока **план**, а не отправка этих команд в native command list; входные Xbox PM4 payload ещё не преобразуются в эту нормализованную модель.

### Текущая граница backend

- The host resolves the selected game folder and installs/verifies runtime packages.
- The Core selects a registered backend, performs preflight, and returns a backend-owned executable path, working directory and argument list.
- The host adds ARMY user/session environment settings and owns the process/session lifecycle.
- The compatibility backend is not mistaken for the ARMY Native graphics engine.

### Этапы

1. Зафиксировать границы модулей и проверяемые контракты.
2. Разобрать исходный код и зависимости текущего upstream runtime.
3. Подключить текущий runtime через backend-адаптер, сохраняя атрибуцию.
4. Переносить независимые подсистемы только после тестов и проверки лицензий.
5. Разрабатывать собственные графические и compatibility-модули по отдельности. Первый нативный модуль уже проверяет DXGI-адаптеры и создание D3D12 device; далее нужны ресурсная модель, очереди/командные списки, синхронизация и трансляция шейдеров.
6. Сравнивать результат с эталонным runtime на одинаковых сборках и сценах.
7. Переключать пользователей на ARMY Native только после подтверждённой стабильности.

### Правила достоверности

- Запланированный модуль не выдаётся за реализованный.
- Наличие DLL не означает, что игра поддерживает соответствующую функцию.
- FPS и совместимость подтверждаются только реальными тестами.
- Основные зависимости отделены от необязательных графических дополнений.

### Лицензии и происхождение

Текущий runtime — отдельный сторонний проект Vodka Continued, распространяемый по GPL-3.0-or-later. ARMY сохраняет указание авторства и лицензии. Любой код, перенесённый из этого проекта, должен сопровождаться соответствующими уведомлениями и выполнением условий GPL. Собственные реализации должны иметь прослеживаемое происхождение и не копировать код без проверки лицензии.

## English

ARMY Engine is developed separately from the launcher UI. The goal is to evolve ARMY from a launcher into a modular compatibility platform without destabilizing the current working build.

### Architecture

- **Implemented Core services:** safe game-installation inspection, backend preflight, backend-owned process specifications, and launch plans that keep backend executable paths and CLI arguments out of the WPF host. The Vodka adapter validates both runtime executables before producing a launch spec; ARMY Native remains explicitly planned.

- **ARMY Host** — UI, settings, profiles, diagnostics, process and session management.
- **ARMY Core** — runtime backend contracts, preflight checks, component management and a shared capability model.
- **Compatibility Backends** — separate compatibility implementations. The first stage uses an adapter for Vodka Continued.
- **Graphics Layer** — Direct3D 12, GPU resource management, graphics pipeline and upscaler integrations.
- **Shader Pipeline** — shader preparation, caching and validation.
- **ARMY Native GPU bootstrap (first implemented slice):** a native C++ module enumerates DXGI hardware adapters and probes Direct3D 12 device creation through a versioned C ABI. Windows CI builds and smoke-tests the ABI. This is host-GPU initialization only, not a game renderer or compatibility runtime.\n- **Graphics Layer (in progress)** — Direct3D 12 device lifecycle, guest GPU resources, command translation, shader pipeline and optional upscaler integrations.\n- **ARMY Native** — the target in-house compatibility implementation. It is not launchable and must not be presented as a working backend until it passes compatibility tests.

### Guest GPU command stream (first protocol slice)

- **Implemented:** an original managed validator for a bounded guest command stream. It tracks resource IDs and lifetimes, validates resource-state transitions and copy ranges, and checks dispatch and draw bounds.
- **Not implemented:** Xbox GPU packet decoding, guest-to-D3D12 command translation, guest virtual-memory mapping, complete texture/format support, shader ISA translation, presentation/swapchain integration or game compatibility.
- This is a validation boundary for future translation, not a game command processor.

### AMD PM4 packet framing (experimental parser slice)

- **Implemented:** bounded structural decoding of Type-0, Type-2 and Type-3 packet framing, including payload-length and stream-size checks and rejection of reserved Type-1 packets.
- **Not implemented:** Xbox-specific packet semantics, register maps, guest GPU virtual addresses, memory mapping, shader ISA translation or D3D12 command submission. This is not an Xbox command processor.

### PM4 opcode catalog (experimental)

The parser annotates a small set of common AMD PM4 opcode IDs (NOP, DISPATCH, DRAW, SET_CONTEXT_REG, SET_SH_REG, INDIRECT_BUFFER and synchronization). Unknown opcode IDs remain unclassified; this catalog does not decode payloads or claim compatibility with a specific Xbox firmware or GPU generation. Type-2 reserved header bits are validated.

### Guest-command to D3D12 translation plan

A first normalized bridge is now present: validated ARMY guest commands (buffer create/destroy, resource barriers, copies, dispatch and draw) are converted into a typed D3D12 operation plan. Common, CopySource, CopyDestination, ShaderRead, UnorderedAccess and RenderTarget map to D3D12 state flags. This is currently a **plan**, not submission to a native command list; Xbox PM4 payloads are not yet decoded into this normalized model.

### Current backend boundary

- The host resolves the selected game folder and installs/verifies runtime packages.
- The Core selects a registered backend, performs preflight, and returns a backend-owned executable path, working directory and argument list.
- The host adds ARMY user/session environment settings and owns the process/session lifecycle.
- The compatibility backend is not mistaken for the ARMY Native graphics engine.

### Stages

1. Define module boundaries and testable contracts.
2. Audit the current upstream runtime source and dependencies.
3. Connect the current runtime through a backend adapter while preserving attribution.
4. Port independent subsystems only after testing and license review.
5. Develop original graphics and compatibility modules independently. The first native module now probes DXGI adapters and D3D12 device creation; the next work is guest resource-state tracking, guest command translation, swapchain/presentation, texture format conversion and shader translation.
6. Compare results against the reference runtime using identical builds and scenes.
7. Switch users to ARMY Native only after stability is demonstrated.

### Accuracy rules

- Planned modules must not be presented as implemented.
- A DLL being present does not mean the game supports that feature.
- FPS and compatibility claims require real tests.
- Required dependencies are kept separate from optional graphics integrations.

### Licensing and provenance

The current runtime is the separate third-party project Vodka Continued, distributed under GPL-3.0-or-later. ARMY preserves attribution and license notices. Any code ported from that project must retain the required notices and comply with GPL terms. Original implementations must have traceable provenance and must not copy code without a license review.
