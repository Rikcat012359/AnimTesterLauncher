using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Drawing;

namespace AnimTesterLauncher;

internal sealed class MemoryInspectorForm : Form
{
    private const uint ProcessVmRead = 0x0010;
    private const uint ProcessVmWrite = 0x0020;
    private const uint ProcessVmOperation = 0x0008;
    private const uint ProcessQueryInformation = 0x0400;
    private const uint MemCommit = 0x1000;
    private const uint PageNoAccess = 0x01;
    private const uint PageGuard = 0x100;
    private const uint PageReadOnly = 0x02;
    private const uint PageReadWrite = 0x04;
    private const uint PageWriteCopy = 0x08;
    private const uint PageExecuteRead = 0x20;
    private const uint PageExecuteReadWrite = 0x40;
    private const uint PageExecuteWriteCopy = 0x80;
    private const int ChunkSize = 64 * 1024;
    private const int MaxResults = 100_000;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryBasicInformation
    {
        public IntPtr BaseAddress;
        public IntPtr AllocationBase;
        public uint AllocationProtect;
        public UIntPtr RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    private sealed record MemoryRegion(ulong Base, ulong Size, uint Protection, uint Type)
    {
        public override string ToString() =>
            $"0x{Base:X16}  |  {Size / 1024,8:N0} KB  |  {ProtectionName(Protection)}  |  {TypeName(Type)}";
    }

    private sealed record ScanResult(ulong Address, string Value)
    {
        public override string ToString() => $"0x{Address:X16}    {Value}";
    }

    private sealed record ScanCandidate(ulong Address, byte[] PreviousValue);
    private enum TelemetryStorageType { Float32, UInt32, UInt16, Int16, UInt8, Int8 }
    private sealed record TelemetryFieldDefinition(
        int PayloadIndex, TelemetryStorageType StorageType, int MarioStateOffset);
    private sealed record TelemetryPattern(TelemetryStorageType StorageType, byte[] Bytes, string FloatRounded);
    private sealed record TelemetryAddressScanResult(List<ulong> Addresses, ulong BytesRead,
        bool ResultLimitReached, bool ReadLimitReached);
    private sealed record SavedTelemetryAddress(
        string Key, string Caption, string Address, string Value, string StorageType,
        int ProcessId, string ProcessName, DateTime SavedAtUtc, string ModuleName, string ModuleOffset);
    private sealed record SavedTelemetryValue(
        string Key, string Caption, string Value, string StorageType, DateTime SavedAtUtc);
    private sealed record FrozenTelemetryValue(
        string Key, string Caption, ulong Address, byte[] Bytes, int ProcessId, string DisplayValue);

    // Offsets from SM64CoopDX's x64 MarioState layout in include/types.h.
    // The bridge transmits MarioState._pointer; every offset is range-checked
    // and validated against stable Lua telemetry before being trusted.
    private static readonly Dictionary<string, TelemetryFieldDefinition> TelemetryFieldDefinitions = new(StringComparer.Ordinal)
    {
        ["playerIndex"] = new(2, TelemetryStorageType.UInt16, 0x000),
        ["positionX"] = new(3, TelemetryStorageType.Float32, 0x064),
        ["positionY"] = new(4, TelemetryStorageType.Float32, 0x068),
        ["positionZ"] = new(5, TelemetryStorageType.Float32, 0x06C),
        ["velocityX"] = new(6, TelemetryStorageType.Float32, 0x07C),
        ["velocityY"] = new(7, TelemetryStorageType.Float32, 0x080),
        ["velocityZ"] = new(8, TelemetryStorageType.Float32, 0x084),
        ["forwardVelocity"] = new(9, TelemetryStorageType.Float32, 0x090),
        ["slideVelocityX"] = new(10, TelemetryStorageType.Float32, 0x088),
        ["slideVelocityZ"] = new(11, TelemetryStorageType.Float32, 0x08C),
        ["action"] = new(12, TelemetryStorageType.UInt32, 0x02C),
        ["previousAction"] = new(13, TelemetryStorageType.UInt32, 0x030),
        ["actionState"] = new(14, TelemetryStorageType.UInt16, 0x03A),
        ["actionTimer"] = new(15, TelemetryStorageType.UInt16, 0x038),
        ["actionArgument"] = new(16, TelemetryStorageType.UInt32, 0x034),
        ["faceAngleX"] = new(17, TelemetryStorageType.Int16, 0x0A0),
        ["faceAngleY"] = new(18, TelemetryStorageType.Int16, 0x0A2),
        ["faceAngleZ"] = new(19, TelemetryStorageType.Int16, 0x0A4),
        ["intendedMagnitude"] = new(20, TelemetryStorageType.Float32, 0x098),
        ["intendedYaw"] = new(21, TelemetryStorageType.Int16, 0x09C),
        ["floorHeight"] = new(22, TelemetryStorageType.Float32, 0x144),
        ["ceilingHeight"] = new(23, TelemetryStorageType.Float32, 0x140),
        ["waterLevel"] = new(24, TelemetryStorageType.Int16, 0x15A),
        ["floorAngle"] = new(25, TelemetryStorageType.Int16, 0x158),
        ["health"] = new(26, TelemetryStorageType.Int16, 0x00A),
        ["coins"] = new(27, TelemetryStorageType.Int16, 0x004),
        ["stars"] = new(28, TelemetryStorageType.Int16, 0x006),
        ["lives"] = new(29, TelemetryStorageType.Int8, 0x008),
        ["cap"] = new(30, TelemetryStorageType.UInt32, 0x010),
        ["capTimer"] = new(31, TelemetryStorageType.UInt16, 0x014),
        ["invincibilityTimer"] = new(32, TelemetryStorageType.Int16, 0x016),
        ["flags"] = new(33, TelemetryStorageType.UInt32, 0x03C),
        ["input"] = new(34, TelemetryStorageType.UInt16, 0x002),
        ["squishTimer"] = new(35, TelemetryStorageType.UInt8, 0x019),
        ["knockbackTimer"] = new(36, TelemetryStorageType.Int8, 0x01B),
        ["wallKickTimer"] = new(37, TelemetryStorageType.UInt8, 0x01C),
        ["doubleJumpTimer"] = new(38, TelemetryStorageType.UInt8, 0x01D),
        ["currentRoom"] = new(39, TelemetryStorageType.Int16, 0x15C),
        ["freeze"] = new(40, TelemetryStorageType.UInt8, 0x00F),
        ["peakHeight"] = new(41, TelemetryStorageType.Float32, 0x094),
        ["quicksandDepth"] = new(42, TelemetryStorageType.Float32, 0x040),
        ["terrainSoundAddend"] = new(43, TelemetryStorageType.UInt32, 0x060),
        ["collidedObjectTypes"] = new(44, TelemetryStorageType.UInt32, 0x0E8)
    };

    private sealed record ScanBatch(
        List<ScanCandidate> Candidates,
        List<ScanResult> Results,
        ulong BytesRead,
        bool ResultLimitReached,
        bool ReadLimitReached);

    private sealed record ProcessItem(int Id, string Title)
    {
        public override string ToString() => string.IsNullOrWhiteSpace(Title)
            ? $"sm64coopdx.exe  (PID {Id})" : $"sm64coopdx.exe — {Title}  (PID {Id})";
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern UIntPtr VirtualQueryEx(IntPtr process, IntPtr address,
        out MemoryBasicInformation information, UIntPtr length);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(IntPtr process, IntPtr address,
        [Out] byte[] buffer, UIntPtr size, out UIntPtr bytesRead);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(IntPtr process, IntPtr address,
        byte[] buffer, UIntPtr size, out UIntPtr bytesWritten);

    private readonly ComboBox _processes = new();
    private readonly CheckBox _allowMemoryEdits = new();
    private readonly TabControl _tabs = new();
    private readonly ListBox _regions = new();
    private readonly TextBox _address = new();
    private readonly NumericUpDown _length = new();
    private readonly RichTextBox _memoryText = new();
    private readonly Label _status = new();
    private readonly ComboBox _dataType = new();
    private readonly ComboBox _scanScope = new();
    private readonly ComboBox _firstScanMode = new();
    private readonly ComboBox _nextScanMode = new();
    private readonly TextBox _scanValue = new();
    private readonly TextBox _scanValueTo = new();
    private readonly TextBox _nextScanValue = new();
    private readonly TextBox _nextScanValueTo = new();
    private readonly ListBox _results = new();
    private readonly Label _scanStatus = new();
    private readonly ToolStripMenuItem _firstScanAction = new("▶  Primeira varredura");
    private readonly ToolStripMenuItem _nextScanAction = new("⟳  Próxima varredura");
    private readonly ToolStripMenuItem _newScanAction = new("↺  Nova varredura");
    private readonly ToolStripMenuItem _editSelectedScanResultAction = new("✎  Editar selecionado");
    private ToolStripMenuItem? _editMemoryModeAction;
    private ToolStripMenuItem? _memoryEditByteAction;
    private readonly Label _memoryModeIndicator = new();
    private readonly List<MemoryRegion> _knownRegions = new();
    private readonly List<ScanCandidate> _candidates = new();
    private IntPtr _processHandle = IntPtr.Zero;
    private int _selectedPid;
    private bool _scanInProgress;
    private bool _updatingEditToggle;
    private readonly string _userDataFolder;
    private readonly System.Windows.Forms.Timer _telemetryTimer = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer _freezeTimer = new() { Interval = 100 };
    private readonly Label _telemetryStatus = new();
    private readonly Dictionary<string, Label> _telemetryValueLabels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ToolStripMenuItem> _telemetryLocateActions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ToolStripMenuItem> _telemetrySaveActions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ToolStripMenuItem> _telemetryFreezeActions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _telemetryActionButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Label> _telemetryMappedLabels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Label> _telemetryFunctioningLabels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Control[]> _telemetryStatusRows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _telemetryRawValues = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _telemetryLastReadBytes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _telemetryLastChangedUtc = new(StringComparer.Ordinal);
    private readonly ToolTip _telemetryToolTip = new();
    private readonly CheckBox _telemetryDirectRead = new();
    private readonly Label _telemetryAddressCount = new();
    private readonly Dictionary<string, SavedTelemetryAddress> _savedTelemetryAddresses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SavedTelemetryValue> _savedTelemetryValues = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ulong> _resolvedTelemetryAddresses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FrozenTelemetryValue> _frozenTelemetryValues = new(StringComparer.Ordinal);
    private static readonly Color TelemetryRowGreen = Color.FromArgb(25, 66, 39);
    private static readonly Color TelemetryRowYellow = Color.FromArgb(78, 66, 29);
    private static readonly Color TelemetryRowRed = Color.FromArgb(76, 34, 35);
    private static readonly Color TelemetryNeutral = Color.FromArgb(15, 24, 18);
    private long _telemetryFrame = -1;
    private ulong _telemetryMarioStateBaseAddress;
    private ulong _telemetryMappedBaseAddress;
    private DateTime _telemetryLastWriteUtc = DateTime.MinValue;
    private bool _telemetryLocateInProgress;
    private bool _updatingDirectTelemetryToggle;
    private string _telemetryLocateStatus = "";
    private string TelemetryAddressFilePath => Path.Combine(_userDataFolder, "coopdx-variable-addresses.json");
    private string LegacyTelemetryAddressFilePath => Path.Combine(_userDataFolder, "sav", "coopdx-variable-addresses.json");
    private string SavedTelemetryValuesFilePath => Path.Combine(_userDataFolder, "coopdx-saved-values.json");

    public MemoryInspectorForm(string userDataFolder)
    {
        _userDataFolder = Path.GetFullPath(userDataFolder);
        LoadSavedTelemetryValues();
        Text = "AnimTester — Explorador de memória";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(980, 680);
        Size = new Size(1220, 820);
        BackColor = Color.FromArgb(10, 15, 12);
        ForeColor = Color.FromArgb(220, 239, 225);
        Font = new Font("Segoe UI", 9F);
        BuildUi();
        RefreshProcesses();
        _telemetryTimer.Tick += (_, _) =>
        {
            if (_tabs.SelectedIndex == 3)
                RefreshCoopDxTelemetry();
            else if (_resolvedTelemetryAddresses.Count > 0)
                RefreshTelemetryMemoryHealth();
            UpdateTelemetryLocateButtons();
        };
        _telemetryTimer.Start();
        _freezeTimer.Tick += (_, _) => ApplyFrozenTelemetryValues();
        _tabs.SelectedIndexChanged += (_, _) =>
        {
            if (_tabs.SelectedIndex == 3)
                RefreshCoopDxTelemetry();
        };
        FormClosed += (_, _) =>
        {
            _telemetryTimer.Stop();
            _telemetryTimer.Dispose();
            _freezeTimer.Stop();
            _freezeTimer.Dispose();
            _frozenTelemetryValues.Clear();
            CloseProcessHandle();
        };
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            Padding = new Padding(14), BackColor = BackColor
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var heading = new Panel { Dock = DockStyle.Fill, BackColor = BackColor };
        heading.Controls.Add(new Label
        {
            Text = "EXPLORADOR DE MEMÓRIA", AutoSize = true, Location = new Point(2, 0),
            Font = new Font("Segoe UI Semibold", 17F, FontStyle.Bold),
            ForeColor = Color.FromArgb(72, 220, 130)
        });
        heading.Controls.Add(new Label
        {
            Text = "Varredura e inspeção de memória • edição opcional com confirmação",
            AutoSize = true, Location = new Point(4, 34),
            ForeColor = Color.FromArgb(151, 177, 158)
        });
        root.Controls.Add(heading, 0, 0);

        var processBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false, BackColor = BackColor,
            Padding = new Padding(0, 5, 0, 0)
        };
        processBar.Controls.Add(StyledLabel("Processo:"));
        _processes.Width = 360;
        _processes.DropDownStyle = ComboBoxStyle.DropDownList;
        StyleControl(_processes);
        _processes.SelectedIndexChanged += (_, _) => SelectProcess();
        processBar.Controls.Add(_processes);
        _allowMemoryEdits.Enabled = false;
        _allowMemoryEdits.CheckedChanged += (_, _) => ToggleMemoryEditMode();
        _allowMemoryEdits.CheckedChanged += (_, _) =>
        {
            if (_editMemoryModeAction is not null
                && _editMemoryModeAction.Checked != _allowMemoryEdits.Checked)
                _editMemoryModeAction.Checked = _allowMemoryEdits.Checked;
            if (_memoryEditByteAction is not null)
                _memoryEditByteAction.Enabled = _allowMemoryEdits.Checked;
            if (!_allowMemoryEdits.Checked && _frozenTelemetryValues.Count > 0)
                ClearFrozenTelemetryValues("Congelamento encerrado porque a edição foi desabilitada.");
            UpdateMemoryModeUi();
            UpdateScanActionStates();
        };

        var processActions = CreateActionsMenu("Ações do processo");
        AddActionMenuItem(processActions, "↻  Atualizar lista de processos",
            (_, _) => RefreshProcesses());
        processActions.Items.Add(new ToolStripSeparator());
        _editMemoryModeAction = new ToolStripMenuItem("Permitir edição")
        {
            CheckOnClick = true,
            Checked = _allowMemoryEdits.Checked,
            ForeColor = Color.FromArgb(255, 210, 145),
            Padding = new Padding(10, 7, 10, 7),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold)
        };
        _editMemoryModeAction.CheckedChanged += (_, _) =>
        {
            if (_allowMemoryEdits.Checked != _editMemoryModeAction.Checked)
                _allowMemoryEdits.Checked = _editMemoryModeAction.Checked;
        };
        processActions.Items.Add(_editMemoryModeAction);

        var processActionsButton = StyledActionsButton(processActions, 108);
        processActionsButton.Margin = new Padding(10, 1, 5, 0);
        processBar.Controls.Add(processActionsButton);

        _memoryModeIndicator.AutoSize = false;
        _memoryModeIndicator.Size = new Size(142, 27);
        _memoryModeIndicator.Margin = new Padding(5, 4, 4, 0);
        _memoryModeIndicator.TextAlign = ContentAlignment.MiddleCenter;
        _memoryModeIndicator.Font = new Font("Segoe UI Semibold", 8F, FontStyle.Bold);
        _memoryModeIndicator.BorderStyle = BorderStyle.FixedSingle;
        processBar.Controls.Add(_memoryModeIndicator);
        UpdateMemoryModeUi();
        root.Controls.Add(processBar, 0, 1);

        _tabs.Dock = DockStyle.Fill;
        _tabs.Controls.Add(BuildScanTab());
        _tabs.Controls.Add(BuildMemoryTab());
        _tabs.Controls.Add(BuildRegionsTab());
        _tabs.Controls.Add(BuildCoopDxDataTab());
        root.Controls.Add(_tabs, 0, 2);
        Controls.Add(root);
    }

    private TabPage BuildScanTab()
    {
        var page = NewTab("Varredura de valores");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
            Padding = new Padding(10), BackColor = page.BackColor
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

        _firstScanAction.Click += async (_, _) => await RunScanAsync(false);
        _nextScanAction.Click += async (_, _) => await RunScanAsync(true);
        _newScanAction.Click += (_, _) => ResetScan();
        _editSelectedScanResultAction.Click += (_, _) =>
        {
            if (_results.SelectedItem is ScanResult result)
                EditMemoryValue(result.Address, _dataType.SelectedIndex, result.Value);
        };

        var firstRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = true, BackColor = page.BackColor,
            Padding = new Padding(0, 5, 0, 0)
        };
        firstRow.Controls.Add(StyledLabel("Tipo:"));
        _dataType.DropDownStyle = ComboBoxStyle.DropDownList;
        _dataType.Items.AddRange(new object[]
        {
            "Byte (unsigned)", "2 Bytes (unsigned)", "4 Bytes (unsigned)", "8 Bytes (unsigned)",
            "Float", "Double", "Byte (signed)", "2 Bytes (signed)", "4 Bytes (signed)", "8 Bytes (signed)"
        });
        _dataType.SelectedIndex = 2;
        _dataType.SelectedIndexChanged += (_, _) =>
        {
            if (!_scanInProgress && _candidates.Count > 0)
                ResetScan();
        };
        _dataType.Width = 150;
        StyleControl(_dataType);
        firstRow.Controls.Add(_dataType);

        firstRow.Controls.Add(StyledLabel("Escopo:"));
        _scanScope.DropDownStyle = ComboBoxStyle.DropDownList;
        _scanScope.Items.AddRange(new object[] { "Todas as regiões legíveis", "Região selecionada na guia Regiões" });
        _scanScope.SelectedIndex = 0;
        _scanScope.Width = 245;
        StyleControl(_scanScope);
        firstRow.Controls.Add(_scanScope);

        firstRow.Controls.Add(StyledLabel("Primeira varredura:"));
        _firstScanMode.DropDownStyle = ComboBoxStyle.DropDownList;
        _firstScanMode.Items.AddRange(new object[]
        {
            "Valor exato", "Maior que", "Menor que", "Entre dois valores", "Valor desconhecido"
        });
        _firstScanMode.SelectedIndex = 0;
        _firstScanMode.Width = 165;
        StyleControl(_firstScanMode);
        _firstScanMode.SelectedIndexChanged += (_, _) => UpdateScanInputState();
        firstRow.Controls.Add(_firstScanMode);

        _scanValue.Width = 88;
        _scanValue.Text = "0";
        _scanValue.PlaceholderText = "Valor";
        StyleControl(_scanValue);
        firstRow.Controls.Add(_scanValue);

        _scanValueTo.Width = 88;
        _scanValueTo.PlaceholderText = "Até";
        _scanValueTo.Enabled = false;
        StyleControl(_scanValueTo);
        firstRow.Controls.Add(_scanValueTo);

        layout.Controls.Add(firstRow, 0, 0);

        var nextRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = true, BackColor = page.BackColor,
            Padding = new Padding(0, 5, 0, 0)
        };
        nextRow.Controls.Add(StyledLabel("Próxima varredura:"));
        _nextScanMode.DropDownStyle = ComboBoxStyle.DropDownList;
        _nextScanMode.Items.AddRange(new object[]
        {
            "Valor exato", "Maior que", "Menor que", "Aumentou", "Diminuiu",
            "Mudou", "Não mudou", "Aumentou por", "Diminuiu por", "Entre dois valores"
        });
        _nextScanMode.SelectedIndex = 5;
        _nextScanMode.Width = 175;
        StyleControl(_nextScanMode);
        _nextScanMode.SelectedIndexChanged += (_, _) => UpdateScanInputState();
        nextRow.Controls.Add(_nextScanMode);

        _nextScanValue.Width = 88;
        _nextScanValue.PlaceholderText = "Valor";
        _nextScanValue.Text = "0";
        StyleControl(_nextScanValue);
        nextRow.Controls.Add(_nextScanValue);

        _nextScanValueTo.Width = 88;
        _nextScanValueTo.PlaceholderText = "Até";
        _nextScanValueTo.Enabled = false;
        StyleControl(_nextScanValueTo);
        nextRow.Controls.Add(_nextScanValueTo);


        var scanActions = CreateActionsMenu("Ações da varredura");
        scanActions.Items.Add(_firstScanAction);
        scanActions.Items.Add(_nextScanAction);
        scanActions.Items.Add(new ToolStripSeparator());
        scanActions.Items.Add(_newScanAction);
        scanActions.Items.Add(new ToolStripSeparator());
        scanActions.Items.Add(_editSelectedScanResultAction);
        nextRow.Controls.Add(StyledActionsButton(scanActions, 112));

        _results.SelectedIndexChanged += (_, _) => UpdateScanActionStates();
        layout.Controls.Add(nextRow, 0, 1);

        _results.Dock = DockStyle.Fill;
        _results.BackColor = Color.FromArgb(7, 12, 9);
        _results.ForeColor = Color.FromArgb(143, 232, 164);
        _results.BorderStyle = BorderStyle.FixedSingle;
        _results.Font = new Font("Consolas", 9.5F);
        _results.HorizontalScrollbar = true;
        _results.DoubleClick += (_, _) =>
        {
            if (_results.SelectedItem is ScanResult result)
            {
                if (_allowMemoryEdits.Checked)
                {
                    EditMemoryValue(result.Address, _dataType.SelectedIndex, result.Value);
                }
                else
                {
                    _address.Text = "0x" + result.Address.ToString("X");
                    _tabs.SelectedIndex = 1;
                    ReadMemoryAtAddress();
                }
            }
        };
        layout.Controls.Add(_results, 0, 2);

        _scanStatus.Dock = DockStyle.Fill;
        _scanStatus.TextAlign = ContentAlignment.MiddleLeft;
        _scanStatus.ForeColor = Color.FromArgb(151, 177, 158);
        _scanStatus.Text = "Use Valor desconhecido para começar; selecione um resultado e use Editar selecionado para alterar o valor.";
        layout.Controls.Add(_scanStatus, 0, 3);
        page.Controls.Add(layout);
        UpdateScanInputState();
        return page;
    }

    private TabPage BuildMemoryTab()
    {
        var page = NewTab("Visualizador de memória");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
            Padding = new Padding(12), BackColor = page.BackColor
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));

        var heading = new Panel { Dock = DockStyle.Fill, BackColor = page.BackColor };
        heading.Controls.Add(new Label
        {
            Text = "VISUALIZADOR DE MEMÓRIA",
            AutoSize = true,
            Location = new Point(2, 0),
            Font = new Font("Segoe UI Semibold", 14F, FontStyle.Bold),
            ForeColor = Color.FromArgb(105, 220, 150)
        });
        heading.Controls.Add(new Label
        {
            Text = "Inspecione uma região por endereço hexadecimal e leia os bytes em grupos.",
            AutoSize = true,
            Location = new Point(4, 29),
            ForeColor = Color.FromArgb(155, 180, 163),
            Font = new Font("Segoe UI", 8.5F)
        });
        layout.Controls.Add(heading, 0, 0);

        var controlsPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(15, 25, 19),
            Padding = new Padding(8),
            BorderStyle = BorderStyle.FixedSingle
        };
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = false,
            BackColor = controlsPanel.BackColor,
            Padding = new Padding(2, 7, 2, 0)
        };
        bar.Controls.Add(StyledLabel("ENDEREÇO (HEX):"));
        _address.Width = 245;
        _address.Text = "0x0";
        _address.PlaceholderText = "Ex.: 0x7FF600001000";
        StyleControl(_address);
        _address.Height = 29;
        bar.Controls.Add(_address);

        bar.Controls.Add(StyledLabel("TAMANHO (BYTES):"));
        _length.Minimum = 16;
        _length.Maximum = 512;
        _length.Increment = 16;
        _length.Value = 128;
        _length.Width = 80;
        StyleControl(_length);
        bar.Controls.Add(_length);

        var memoryActions = CreateActionsMenu("Ações do visualizador");
        AddActionMenuItem(memoryActions, "↻  Ler memória", (_, _) => ReadMemoryAtAddress());
        memoryActions.Items.Add(new ToolStripSeparator());
        _memoryEditByteAction = AddActionMenuItem(
            memoryActions,
            "✎  Editar byte selecionado",
            (_, _) => TryEditSelectedMemoryByte(),
            _allowMemoryEdits.Checked);
        var actionsButton = StyledActionsButton(memoryActions, 112);
        actionsButton.Margin = new Padding(8, 0, 2, 0);
        bar.Controls.Add(actionsButton);
        controlsPanel.Controls.Add(bar);
        layout.Controls.Add(controlsPanel, 0, 1);

        _memoryText.Dock = DockStyle.Fill;
        _memoryText.Multiline = true;
        _memoryText.ReadOnly = true;
        _memoryText.WordWrap = false;
        _memoryText.ScrollBars = RichTextBoxScrollBars.Both;
        _memoryText.BackColor = Color.FromArgb(7, 13, 10);
        _memoryText.ForeColor = Color.FromArgb(143, 232, 164);
        _memoryText.BorderStyle = BorderStyle.FixedSingle;
        _memoryText.Font = new Font("Consolas", 10.5F);
        _memoryText.Cursor = Cursors.Hand;
        _memoryText.HideSelection = false;
        _memoryText.DetectUrls = false;
        _memoryText.MouseDoubleClick += (_, e) => TryEditByteAtPosition(e.Location);
        _memoryText.ContextMenuStrip = memoryActions;
        layout.Controls.Add(_memoryText, 0, 2);

        var statusPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(17, 27, 21),
            Padding = new Padding(8, 0, 8, 0)
        };
        _status.Dock = DockStyle.Fill;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.ForeColor = Color.FromArgb(164, 190, 171);
        _status.Font = new Font("Segoe UI", 8.5F);
        _status.Text = "Informe um endereço e use Ações > Ler memória. Duplo clique em um byte hexadecimal para editá-lo.";
        statusPanel.Controls.Add(_status);
        layout.Controls.Add(statusPanel, 0, 3);
        page.Controls.Add(layout);
        return page;
    }

    private TabPage BuildRegionsTab()
    {
        var page = NewTab("Regiões do processo");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            Padding = new Padding(10), BackColor = page.BackColor
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = page.BackColor };
        var scan = StyledButton("Atualizar regiões", 145);
        scan.Click += (_, _) => ScanRegions();
        bar.Controls.Add(scan);
        bar.Controls.Add(StyledLabel("Selecione uma região para usá-la na guia Varredura."));
        layout.Controls.Add(bar, 0, 0);

        _regions.Dock = DockStyle.Fill;
        _regions.IntegralHeight = false;
        _regions.BackColor = Color.FromArgb(7, 12, 9);
        _regions.ForeColor = Color.FromArgb(205, 230, 211);
        _regions.BorderStyle = BorderStyle.FixedSingle;
        _regions.Font = new Font("Consolas", 9F);
        _regions.SelectedIndexChanged += (_, _) =>
        {
            if (_regions.SelectedItem is MemoryRegion region)
            {
                _address.Text = "0x" + region.Base.ToString("X");
                _scanScope.SelectedIndex = 1;
            }
        };
        layout.Controls.Add(_regions, 0, 1);
        page.Controls.Add(layout);
        return page;
    }

    private TabPage BuildCoopDxDataTab()
    {
        var page = NewTab("Dados do CoopDX");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(10),
            BackColor = page.BackColor
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new Panel { Dock = DockStyle.Fill, BackColor = page.BackColor };
        header.Controls.Add(new Label
        {
            Text = "DADOS CONHECIDOS DO MARIO",
            AutoSize = true,
            Location = new Point(2, 0),
            Font = new Font("Segoe UI Semibold", 12F, FontStyle.Bold),
            ForeColor = Color.FromArgb(72, 220, 130)
        });
        header.Controls.Add(new Label
        {
            Text = "Endereço = variável localizada • Atividade = mudança observada nos últimos 10 s • Cor resume o estado",
            AutoSize = true,
            Location = new Point(4, 27),
            ForeColor = Color.FromArgb(151, 177, 158)
        });

        _telemetryDirectRead.Text = "Ler diretamente da memória";
        _telemetryDirectRead.AutoSize = true;
        _telemetryDirectRead.Location = new Point(805, 3);
        _telemetryDirectRead.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _telemetryDirectRead.ForeColor = Color.FromArgb(143, 232, 164);
        _telemetryDirectRead.BackColor = header.BackColor;
        _telemetryDirectRead.Enabled = false;
        _telemetryToolTip.SetToolTip(_telemetryDirectRead,
            "Ativa a leitura direta de todos os endereços que já foram salvos. Campos não localizados continuam visíveis como Não Mapeada.");
        _telemetryDirectRead.CheckedChanged += (_, _) =>
        {
            if (_updatingDirectTelemetryToggle)
                return;
            _telemetryLocateStatus = _telemetryDirectRead.Checked
                ? "Leitura direta ativa; os valores agora vêm do processo."
                : "Leitura pelo arquivo de telemetria do mod.";
            if (_tabs.SelectedIndex == 3)
                RefreshCoopDxTelemetry();
        };
        header.Controls.Add(_telemetryDirectRead);

        _telemetryAddressCount.AutoSize = false;
        _telemetryAddressCount.Size = new Size(350, 22);
        _telemetryAddressCount.Location = new Point(805, 29);
        _telemetryAddressCount.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _telemetryAddressCount.TextAlign = ContentAlignment.MiddleRight;
        _telemetryAddressCount.ForeColor = Color.FromArgb(151, 177, 158);
        _telemetryAddressCount.Font = new Font("Segoe UI", 8F);
        header.Controls.Add(_telemetryAddressCount);
        layout.Controls.Add(header, 0, 0);

        var body = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = page.BackColor,
            Padding = new Padding(2)
        };

        body.Controls.Add(CreateTelemetryGroup("Posição", 112,
            ("positionX", "X"),
            ("positionY", "Y"),
            ("positionZ", "Z")));

        body.Controls.Add(CreateTelemetryGroup("Velocidade", 184,
            ("velocityX", "Velocidade X"),
            ("velocityY", "Velocidade Y"),
            ("velocityZ", "Velocidade Z"),
            ("forwardVelocity", "Forward velocity"),
            ("slideVelocityX", "Slide X"),
            ("slideVelocityZ", "Slide Z")));

        body.Controls.Add(CreateTelemetryGroup("Ação atual", 160,
            ("action", "Action"),
            ("previousAction", "Previous action"),
            ("actionState", "Action state"),
            ("actionTimer", "Action timer"),
            ("actionArgument", "Action argument")));

        body.Controls.Add(CreateTelemetryGroup("Mundo e colisão", 208,
            ("floorHeight", "Floor Y"),
            ("ceilingHeight", "Ceiling Y"),
            ("waterLevel", "Water level"),
            ("floorAngle", "Floor angle"),
            ("currentRoom", "Room"),
            ("peakHeight", "Peak height"),
            ("quicksandDepth", "Quicksand depth")));

        body.Controls.Add(CreateTelemetryGroup("Estado do Mario", 232,
            ("playerIndex", "Índice local"),
            ("health", "Health"),
            ("coins", "Coins"),
            ("stars", "Stars"),
            ("lives", "Lives"),
            ("cap", "Cap"),
            ("capTimer", "Cap timer"),
            ("invincibilityTimer", "Invincibility timer")));

        body.Controls.Add(CreateTelemetryGroup("Ângulos, flags e timers", 318,
            ("faceAngleX", "Face angle X"),
            ("faceAngleY", "Face angle Y"),
            ("faceAngleZ", "Face angle Z"),
            ("intendedMagnitude", "Intended magnitude"),
            ("intendedYaw", "Intended yaw"),
            ("flags", "Flags"),
            ("input", "Input"),
            ("squishTimer", "Squish timer"),
            ("knockbackTimer", "Knockback timer"),
            ("wallKickTimer", "Wall kick timer"),
            ("doubleJumpTimer", "Double jump timer"),
            ("freeze", "Frozen")));

        body.Controls.Add(CreateTelemetryGroup("Outros dados", 136,
            ("frame", "Amostra"),
            ("terrainSoundAddend", "Terrain sound"),
            ("collidedObjectTypes", "Collided object types")));

        layout.Controls.Add(body, 0, 1);

        _telemetryStatus.Dock = DockStyle.Bottom;
        _telemetryStatus.Height = 28;
        _telemetryStatus.TextAlign = ContentAlignment.MiddleLeft;
        _telemetryStatus.ForeColor = Color.FromArgb(151, 177, 158);
        _telemetryStatus.Text = "Aguardando o mod CoopDX Memory Bridge. Instale e habilite em Mods & Gamemodes.";
        page.Controls.Add(layout);
        page.Controls.Add(_telemetryStatus);
        _telemetryStatus.BringToFront();
        return page;
    }

    private GroupBox CreateTelemetryGroup(
        string title, int height, params (string Key, string Caption)[] fields)
    {
        var group = new GroupBox
        {
            Text = title,
            Width = 535,
            Height = height,
            Padding = new Padding(10),
            Margin = new Padding(5),
            BackColor = Color.FromArgb(15, 24, 18),
            ForeColor = Color.FromArgb(113, 220, 145),
            Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold)
        };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = fields.Length,
            BackColor = group.BackColor,
            Padding = new Padding(2)
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));

        for (int i = 0; i < fields.Length; i++)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            string key = fields[i].Key;
            string fieldCaption = fields[i].Caption;
            bool hasMemoryField = TelemetryFieldDefinitions.ContainsKey(key);

            var caption = new Label
            {
                Text = fieldCaption + ":",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(190, 216, 198),
                Font = new Font("Segoe UI", 8.2F),
                AutoEllipsis = true,
                BackColor = TelemetryNeutral
            };
            var value = new Label
            {
                Text = "—",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(143, 232, 164),
                Font = new Font("Consolas", 8.5F),
                AutoEllipsis = true,
                BackColor = TelemetryNeutral
            };
            var mapped = new Label
            {
                Text = hasMemoryField ? "Não mapeada" : "—",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = hasMemoryField ? Color.FromArgb(255, 120, 120) : Color.Gray,
                Font = new Font("Segoe UI", 7.7F),
                AutoEllipsis = true,
                BackColor = TelemetryNeutral
            };
            var functioning = new Label
            {
                Text = hasMemoryField ? "Sem mudança recente" : "—",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = hasMemoryField ? Color.FromArgb(255, 120, 120) : Color.Gray,
                Font = new Font("Segoe UI", 7.5F),
                AutoEllipsis = true,
                BackColor = TelemetryNeutral
            };

            _telemetryValueLabels[key] = value;
            table.Controls.Add(caption, 0, i);
            table.Controls.Add(value, 1, i);
            table.Controls.Add(mapped, 2, i);
            table.Controls.Add(functioning, 3, i);

            if (hasMemoryField)
            {
                _telemetryMappedLabels[key] = mapped;
                _telemetryFunctioningLabels[key] = functioning;
                _telemetryStatusRows[key] = new Control[] { caption, value, mapped, functioning };

                var actionsMenu = CreateActionsMenu("Ações da variável");
                var locateAction = AddActionMenuItem(
                    actionsMenu,
                    "⌕  Localizar endereço",
                    async (_, _) => await LocateTelemetryVariableAsync(key, fieldCaption));
                actionsMenu.Items.Add(new ToolStripSeparator());
                var saveAction = AddActionMenuItem(
                    actionsMenu,
                    "▣  Salvar variável",
                    (_, _) => SaveOrEditTelemetryValue(key, fieldCaption));
                actionsMenu.Items.Add(new ToolStripSeparator());
                var freezeAction = AddActionMenuItem(
                    actionsMenu,
                    "❄  Congelar variável",
                    (_, _) => ToggleFreezeTelemetryVariable(key, fieldCaption),
                    false);

                _telemetryLocateActions[key] = locateAction;
                _telemetrySaveActions[key] = saveAction;
                _telemetryFreezeActions[key] = freezeAction;

                var actionsButton = StyledActionsButton(actionsMenu, 92);
                actionsButton.Height = 22;
                actionsButton.Font = new Font("Segoe UI", 7.5F, FontStyle.Bold);
                actionsButton.Margin = new Padding(2, 1, 2, 1);
                actionsButton.Enabled = false;
                _telemetryActionButtons[key] = actionsButton;
                _telemetryToolTip.SetToolTip(actionsButton,
                    "Abrir as ações disponíveis para esta variável: localizar, salvar ou editar.");
                table.Controls.Add(actionsButton, 4, i);
            }
            else
            {
                var unavailable = StyledButton("—", 92);
                unavailable.Height = 22;
                unavailable.Enabled = false;
                unavailable.Margin = new Padding(2, 1, 2, 1);
                _telemetryToolTip.SetToolTip(unavailable,
                    "Este dado é apenas informativo e não corresponde a um campo editável de MarioState.");
                table.Controls.Add(unavailable, 4, i);
            }
        }

        group.Controls.Add(table);
        return group;
    }

    private void RefreshCoopDxTelemetry()
    {
        bool directMode = _telemetryDirectRead.Checked;
        string storagePath = Path.Combine(_userDataFolder, "sav", "coopdx-memory-bridge.sav");
        if (!File.Exists(storagePath))
        {
            _telemetryRawValues.Clear();
            _telemetryFrame = -1;
            _telemetryLastWriteUtc = DateTime.MinValue;
            UpdateTelemetryLocateButtons();
            if (directMode)
                RefreshCoopDxDirectMemory();
            else
            {
                RefreshTelemetryMemoryHealth();
                _telemetryStatus.Text =
                    "Sem telemetria. Use Atualizar mods + iniciar jogo e habilite CoopDX Memory Bridge em Mods & Gamemodes.";
            }
            return;
        }

        string? payload = null;
        DateTime lastWriteUtc;
        try
        {
            lastWriteUtc = File.GetLastWriteTimeUtc(storagePath);
            using var stream = new FileStream(
                storagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                string trimmed = line.Trim();
                if (trimmed.StartsWith("telemetry=", StringComparison.Ordinal))
                {
                    payload = trimmed.Substring("telemetry=".Length);
                    break;
                }
            }
        }
        catch (IOException)
        {
            if (directMode)
                RefreshCoopDxDirectMemory();
            else
            {
                RefreshTelemetryMemoryHealth();
                _telemetryStatus.Text = "O arquivo de telemetria está sendo atualizado pelo jogo. Aguardando a próxima leitura...";
            }
            return;
        }
        catch (UnauthorizedAccessException)
        {
            if (directMode)
                RefreshCoopDxDirectMemory();
            else
            {
                RefreshTelemetryMemoryHealth();
                _telemetryStatus.Text = "Sem permissão para ler a telemetria em " + storagePath;
            }
            return;
        }

        if (string.IsNullOrWhiteSpace(payload))
        {
            if (directMode)
                RefreshCoopDxDirectMemory();
            else
            {
                RefreshTelemetryMemoryHealth();
                _telemetryStatus.Text = "Arquivo encontrado, mas ainda não há uma amostra válida. Entre em uma partida.";
            }
            return;
        }

        string[] values = payload.Split('|');
        bool legacyPayload = values.Length == 45
            && string.Equals(values[0], "CDX1", StringComparison.Ordinal);
        bool pointerPayload = values.Length == 46
            && string.Equals(values[0], "CDX2", StringComparison.Ordinal);
        if (!legacyPayload && !pointerPayload)
        {
            _telemetryRawValues.Clear();
            _telemetryFrame = -1;
            _telemetryMarioStateBaseAddress = 0;
            UpdateTelemetryLocateButtons();
            if (directMode)
                RefreshCoopDxDirectMemory();
            else
            {
                RefreshTelemetryMemoryHealth();
                _telemetryStatus.Text = "Formato de telemetria incompatível. Atualize o mod pelo Launcher e reinicie o jogo.";
            }
            return;
        }

        _telemetryMarioStateBaseAddress = 0;
        if (pointerPayload && IntPtr.Size == 8
            && ulong.TryParse(values[45], NumberStyles.Integer,
                CultureInfo.InvariantCulture, out ulong marioStateBase)
            && marioStateBase > uint.MaxValue)
            _telemetryMarioStateBaseAddress = marioStateBase;

        _telemetryLastWriteUtc = lastWriteUtc;
        if (long.TryParse(values[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long sampleFrame)
            && sampleFrame > _telemetryFrame)
        {
            _telemetryFrame = sampleFrame;
            _telemetryRawValues.Clear();
            foreach (var definition in TelemetryFieldDefinitions)
                _telemetryRawValues[definition.Key] = values[definition.Value.PayloadIndex];
        }

        if (_telemetryMarioStateBaseAddress != 0)
            MapTelemetryAddressesFromLua(values);

        if (!uint.TryParse(values[12], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint action))
        {
            _telemetryStatus.Text = "A amostra contém um ID de ação inválido.";
            return;
        }
        uint.TryParse(values[13], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint previousAction);

        SetTelemetryValue("frame", values[1]);
        SetTelemetryValue("playerIndex", values[2]);
        SetTelemetryValue("positionX", TelemetryNumber(values, 3));
        SetTelemetryValue("positionY", TelemetryNumber(values, 4));
        SetTelemetryValue("positionZ", TelemetryNumber(values, 5));
        SetTelemetryValue("velocityX", TelemetryNumber(values, 6));
        SetTelemetryValue("velocityY", TelemetryNumber(values, 7));
        SetTelemetryValue("velocityZ", TelemetryNumber(values, 8));
        SetTelemetryValue("forwardVelocity", TelemetryNumber(values, 9));
        SetTelemetryValue("slideVelocityX", TelemetryNumber(values, 10));
        SetTelemetryValue("slideVelocityZ", TelemetryNumber(values, 11));
        SetTelemetryValue("action", MarioActionNames.GetName(action) + "  (0x" + action.ToString("X8", CultureInfo.InvariantCulture) + ")");
        SetTelemetryValue("previousAction", MarioActionNames.GetName(previousAction) + "  (0x" + previousAction.ToString("X8", CultureInfo.InvariantCulture) + ")");
        SetTelemetryValue("actionState", values[14]);
        SetTelemetryValue("actionTimer", values[15]);
        SetTelemetryValue("actionArgument", values[16]);
        SetTelemetryValue("faceAngleX", values[17]);
        SetTelemetryValue("faceAngleY", values[18]);
        SetTelemetryValue("faceAngleZ", values[19]);
        SetTelemetryValue("intendedMagnitude", TelemetryNumber(values, 20));
        SetTelemetryValue("intendedYaw", values[21]);
        SetTelemetryValue("floorHeight", TelemetryNumber(values, 22));
        SetTelemetryValue("ceilingHeight", TelemetryNumber(values, 23));
        SetTelemetryValue("waterLevel", values[24]);
        SetTelemetryValue("floorAngle", values[25]);
        SetTelemetryValue("health", values[26]);
        SetTelemetryValue("coins", values[27]);
        SetTelemetryValue("stars", values[28]);
        SetTelemetryValue("lives", values[29]);
        SetTelemetryValue("cap", values[30]);
        SetTelemetryValue("capTimer", values[31]);
        SetTelemetryValue("invincibilityTimer", values[32]);
        SetTelemetryValue("flags", FormatTelemetryHex(values[33]));
        SetTelemetryValue("input", FormatTelemetryHex(values[34]));
        SetTelemetryValue("squishTimer", values[35]);
        SetTelemetryValue("knockbackTimer", values[36]);
        SetTelemetryValue("wallKickTimer", values[37]);
        SetTelemetryValue("doubleJumpTimer", values[38]);
        SetTelemetryValue("currentRoom", values[39]);
        SetTelemetryValue("freeze", values[40] == "1" ? "Sim" : "Não");
        SetTelemetryValue("peakHeight", TelemetryNumber(values, 41));
        SetTelemetryValue("quicksandDepth", TelemetryNumber(values, 42));
        SetTelemetryValue("terrainSoundAddend", values[43]);
        SetTelemetryValue("collidedObjectTypes", FormatTelemetryHex(values[44]));

        TimeSpan age = DateTime.UtcNow - lastWriteUtc;
        string freshness = age <= TimeSpan.FromSeconds(3)
            ? "AO VIVO"
            : "DADOS ANTIGOS — confira se o jogo está aberto e se o mod está habilitado";
        string locateStatus = string.IsNullOrWhiteSpace(_telemetryLocateStatus)
            ? ""
            : " • " + _telemetryLocateStatus;
        UpdateTelemetryLocateButtons();
        if (directMode)
            RefreshCoopDxDirectMemory();
        else
        {
            RefreshTelemetryMemoryHealth();
            _telemetryStatus.Text =
                $"{freshness} • arquivo atualizado em {lastWriteUtc.ToLocalTime():HH:mm:ss} • jogador local (índice 0){locateStatus}";
        }
    }

    private void SetTelemetryValue(string key, string value)
    {
        if (_telemetryValueLabels.TryGetValue(key, out Label? label))
            label.Text = value;
    }

    private void UpdateTelemetryLocateButtons()
    {
        bool fresh = _telemetryFrame >= 0
            && DateTime.UtcNow - _telemetryLastWriteUtc <= TimeSpan.FromSeconds(3);
        bool available = !_telemetryLocateInProgress
            && _processHandle != IntPtr.Zero
            && _selectedPid > 0
            && fresh;

        foreach (var entry in _telemetryLocateActions)
        {
            string key = entry.Key;
            bool mapped = _resolvedTelemetryAddresses.ContainsKey(key);
            bool saved = _savedTelemetryValues.ContainsKey(key);
            entry.Value.Text = mapped ? "⌕  Ver endereço" : "⌕  Localizar endereço";
            entry.Value.Enabled = available && (mapped || _telemetryRawValues.ContainsKey(key));

            bool savedAddressUsable = saved && mapped && CanReadSavedTelemetryField(key);
            if (_telemetrySaveActions.TryGetValue(key, out ToolStripMenuItem? saveAction))
            {
                saveAction.Text = saved ? "✎  Editar variável" : "▣  Salvar variável";
                bool canSaveNew = available && mapped && _telemetryRawValues.ContainsKey(key);
                saveAction.Enabled = !_telemetryLocateInProgress
                    && (savedAddressUsable || (!saved && canSaveNew));
            }

            bool frozen = _frozenTelemetryValues.ContainsKey(key);
            if (_telemetryFreezeActions.TryGetValue(key, out ToolStripMenuItem? freezeAction))
            {
                freezeAction.Text = frozen ? "■  Descongelar variável" : "❄  Congelar variável";
                freezeAction.Enabled = frozen
                    || (savedAddressUsable && _allowMemoryEdits.Checked && !_telemetryLocateInProgress);
            }

            if (_telemetryActionButtons.TryGetValue(key, out Button? actionsButton))
            {
                bool saveEnabled = _telemetrySaveActions.TryGetValue(key, out ToolStripMenuItem? action)
                    && action.Enabled;
                bool freezeEnabled = _telemetryFreezeActions.TryGetValue(key, out ToolStripMenuItem? freeze)
                    && freeze.Enabled;
                actionsButton.Enabled = entry.Value.Enabled || saveEnabled || freezeEnabled;
            }
        }
    }

    private void MapTelemetryAddressesFromLua(string[] values)
    {
        if (_processHandle == IntPtr.Zero || _selectedPid <= 0
            || _telemetryMarioStateBaseAddress == 0
            || _telemetryMarioStateBaseAddress == _telemetryMappedBaseAddress)
            return;

        try
        {
            // Confirm that the Lua CObject points to MarioState[0], then check
            // multiple stable fields to guard against a changed native layout.
            int signatureMatches = 0;
            bool playerIndexMatches = false;
            string[] signatureKeys = { "playerIndex", "health", "coins", "stars", "lives", "currentRoom" };
            foreach (string key in signatureKeys)
            {
                if (!TelemetryFieldDefinitions.TryGetValue(key, out TelemetryFieldDefinition? definition))
                    continue;
                if (!TryReadMarioStateField(_telemetryMarioStateBaseAddress, definition,
                    out _, out byte[] bytes))
                    continue;
                if (!TryBuildTelemetryPattern(definition.StorageType,
                    values[definition.PayloadIndex], out TelemetryPattern pattern, out _)
                    || !MatchesTelemetryPattern(bytes, 0, pattern))
                    continue;

                signatureMatches++;
                if (key == "playerIndex")
                    playerIndexMatches = BitConverter.ToUInt16(bytes, 0) == 0;
            }

            if (!playerIndexMatches || signatureMatches < 3)
            {
                _telemetryLocateStatus =
                    "O Lua enviou o ponteiro, mas a estrutura nativa não passou pela validação. Nenhum endereço foi salvo.";
                return;
            }

            var mapped = new Dictionary<string, ulong>(StringComparer.Ordinal);
            foreach (var definition in TelemetryFieldDefinitions)
            {
                if (TryReadMarioStateField(_telemetryMarioStateBaseAddress,
                    definition.Value, out ulong address, out _))
                    mapped[definition.Key] = address;
            }

            if (!mapped.ContainsKey("playerIndex") || mapped.Count == 0)
            {
                _telemetryLocateStatus = "O ponteiro Lua foi recebido, mas os campos não estão legíveis no processo.";
                return;
            }

            SaveLuaMappedTelemetryAddresses(mapped, values, _telemetryMarioStateBaseAddress, _selectedPid);
            _resolvedTelemetryAddresses.Clear();
            foreach (var entry in mapped)
                _resolvedTelemetryAddresses[entry.Key] = entry.Value;

            _telemetryLastReadBytes.Clear();
            _telemetryLastChangedUtc.Clear();
            _telemetryMappedBaseAddress = mapped.Count == TelemetryFieldDefinitions.Count
                ? _telemetryMarioStateBaseAddress
                : 0;
            RefreshDirectTelemetryAvailability();
            _telemetryLocateStatus =
                $"Endereços obtidos diretamente pelo Lua: {mapped.Count}/{TelemetryFieldDefinitions.Count}.";
        }
        catch (Exception ex)
        {
            _telemetryLocateStatus = "Falha ao obter endereços pelo Lua: " + ex.Message;
        }
    }

    private bool TryReadMarioStateField(
        ulong baseAddress, TelemetryFieldDefinition definition,
        out ulong fieldAddress, out byte[] bytes)
    {
        fieldAddress = 0;
        bytes = Array.Empty<byte>();
        if (baseAddress == 0 || baseAddress > ulong.MaxValue - (ulong)definition.MarioStateOffset)
            return false;

        fieldAddress = baseAddress + (ulong)definition.MarioStateOffset;
        int width = GetTelemetryWidth(definition.StorageType);
        bytes = new byte[width];
        bool ok = ReadProcessMemory(_processHandle,
            new IntPtr(unchecked((long)fieldAddress)),
            bytes, (UIntPtr)width, out UIntPtr bytesRead);
        return ok && bytesRead.ToUInt64() == (ulong)width;
    }

    private void SaveLuaMappedTelemetryAddresses(
        Dictionary<string, ulong> mapped, string[] values, ulong baseAddress, int processId)
    {
        List<SavedTelemetryAddress> existing = ReadSavedTelemetryAddressFile();
        var existingByKey = new Dictionary<string, SavedTelemetryAddress>(StringComparer.Ordinal);
        foreach (SavedTelemetryAddress item in existing)
            if (!string.IsNullOrWhiteSpace(item.Key))
                existingByKey[item.Key] = item;

        (string moduleName, string baseModuleOffsetText) = FindContainingModule(processId, baseAddress);
        string cleanBaseOffset = baseModuleOffsetText.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? baseModuleOffsetText[2..] : baseModuleOffsetText;
        ulong baseModuleOffset = 0;
        bool hasModuleOffset = !string.IsNullOrWhiteSpace(moduleName)
            && ulong.TryParse(cleanBaseOffset, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out baseModuleOffset);

        var updated = existing
            .Where(item => !TelemetryFieldDefinitions.ContainsKey(item.Key))
            .ToList();
        bool changed = updated.Count != existing.Count;

        foreach (var definition in TelemetryFieldDefinitions)
        {
            if (!mapped.TryGetValue(definition.Key, out ulong address))
                continue;

            string addressText = $"0x{address:X16}";
            string typeName = GetTelemetryStorageName(definition.Value.StorageType);
            string offsetText = hasModuleOffset
                ? $"0x{baseModuleOffset + (ulong)definition.Value.MarioStateOffset:X}"
                : "";

            if (existingByKey.TryGetValue(definition.Key, out SavedTelemetryAddress? old)
                && old.ProcessId == processId
                && string.Equals(old.Address, addressText, StringComparison.OrdinalIgnoreCase)
                && string.Equals(old.StorageType, typeName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(old.ModuleName, moduleName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(old.ModuleOffset, offsetText, StringComparison.OrdinalIgnoreCase))
            {
                updated.Add(old);
                continue;
            }

            changed = true;
            updated.Add(new SavedTelemetryAddress(
                definition.Key, definition.Key, addressText,
                values[definition.Value.PayloadIndex], typeName,
                processId, "sm64coopdx.exe", DateTime.UtcNow, moduleName, offsetText));
        }

        if (!changed)
            return;

        Directory.CreateDirectory(_userDataFolder);
        File.WriteAllText(TelemetryAddressFilePath,
            JsonSerializer.Serialize(updated, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));
    }

    private async Task LocateTelemetryVariableAsync(string key, string caption)
    {
        if (!TelemetryFieldDefinitions.TryGetValue(key, out TelemetryFieldDefinition? definition))
            return;

        if (_processHandle == IntPtr.Zero || _selectedPid <= 0)
        {
            _telemetryLocateStatus = "Conecte ao processo SM64CoopDX primeiro.";
            UpdateTelemetryLocateButtons();
            return;
        }

        if (_resolvedTelemetryAddresses.TryGetValue(key, out ulong luaAddress))
        {
            MessageBox.Show(
                this,
                $"O Lua forneceu o endereço nativo de {caption}.\n\nEndereço: 0x{luaAddress:X16}\nBase de MarioState: 0x{_telemetryMarioStateBaseAddress:X16}\nPID: {_selectedPid}\n\nNenhuma varredura geral foi necessária.",
                "Endereço obtido pelo Lua",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        if (_telemetryFrame < 0 || DateTime.UtcNow - _telemetryLastWriteUtc > TimeSpan.FromSeconds(3)
            || !_telemetryRawValues.TryGetValue(key, out string? initialValue))
        {
            _telemetryLocateStatus = "Aguardando uma amostra recente do CoopDX; os botões só funcionam com dados AO VIVO.";
            UpdateTelemetryLocateButtons();
            return;
        }

        if (!TryBuildTelemetryPattern(definition.StorageType, initialValue,
            out TelemetryPattern? initialPattern, out string patternError))
        {
            _telemetryLocateStatus = $"Não foi possível interpretar {caption}: {patternError}";
            UpdateTelemetryLocateButtons();
            return;
        }

        if (_knownRegions.Count == 0)
            ScanRegions();
        if (_knownRegions.Count == 0)
        {
            _telemetryLocateStatus = "Não encontrei regiões legíveis no processo.";
            UpdateTelemetryLocateButtons();
            return;
        }

        int processId = _selectedPid;
        long initialFrame = _telemetryFrame;
        IntPtr handle = _processHandle;
        List<MemoryRegion> regions = new(_knownRegions);
        _telemetryLocateInProgress = true;
        _telemetryLocateStatus = $"Procurando {caption} na memória...";
        _processes.Enabled = false;
        UpdateTelemetryLocateButtons();

        try
        {
            TelemetryAddressScanResult scan = await Task.Run(
                () => FindTelemetryAddresses(handle, regions, initialPattern));

            if (IsDisposed || processId != _selectedPid)
                return;

            if (scan.Addresses.Count == 0)
            {
                _telemetryLocateStatus = scan.ReadLimitReached
                    ? "A busca atingiu o limite de leitura de 512 MB sem confirmar um endereço."
                    : $"Nenhum endereço correspondeu ao valor atual de {caption}.";
                if (scan.ResultLimitReached)
                    _telemetryLocateStatus += " O limite de candidatos também foi atingido.";
                return;
            }

            if (scan.ResultLimitReached || scan.ReadLimitReached)
            {
                _telemetryLocateStatus =
                    $"A busca de {caption} foi inconclusiva: o limite de segurança da varredura foi atingido ({scan.Addresses.Count:N0} candidatos).";
                return;
            }

            _telemetryLocateStatus =
                $"{scan.Addresses.Count:N0} candidato(s) para {caption}; validando na próxima amostra...";
            bool receivedNextSample = false;
            for (int attempt = 0; attempt < 60; attempt++)
            {
                await Task.Delay(100);
                if (IsDisposed || processId != _selectedPid)
                    return;

                if (_telemetryFrame > initialFrame
                    && DateTime.UtcNow - _telemetryLastWriteUtc <= TimeSpan.FromSeconds(3))
                {
                    receivedNextSample = true;
                    break;
                }
            }

            if (!receivedNextSample || !_telemetryRawValues.TryGetValue(key, out string? nextValue)
                || !TryBuildTelemetryPattern(definition.StorageType, nextValue,
                    out TelemetryPattern? nextPattern, out patternError))
            {
                _telemetryLocateStatus =
                    $"Não chegou uma nova amostra válida para confirmar {caption}. Mantenha o jogo rodando e tente novamente.";
                return;
            }

            List<ulong> confirmed = await Task.Run(
                () => ConfirmTelemetryAddresses(handle, scan.Addresses, nextPattern));

            if (IsDisposed || processId != _selectedPid)
                return;

            if (confirmed.Count != 1)
            {
                _telemetryLocateStatus = confirmed.Count == 0
                    ? $"O valor de {caption} mudou, mas nenhum candidato acompanhou a próxima amostra. Tente novamente."
                    : $"{confirmed.Count:N0} endereços ainda correspondem a {caption}; não salvei porque a localização não é única.";
                return;
            }

            ulong address = confirmed[0];
            string savePath = SaveTelemetryAddress(
                key, caption, address, nextValue, definition.StorageType, processId);

            (string moduleName, string moduleOffset) = FindContainingModule(processId, address);
            if (_telemetryLocateActions.TryGetValue(key, out ToolStripMenuItem? locateAction))
                locateAction.Text = "⌕  Ver endereço";
            if (_telemetryActionButtons.TryGetValue(key, out Button? actionButton))
                _telemetryToolTip.SetToolTip(actionButton,
                    $"Endereço: 0x{address:X16}\nPID: {processId}\nMódulo: {moduleName}\nOffset: {moduleOffset}");

            _telemetryLocateStatus = $"{caption}: endereço confirmado e salvo em {Path.GetFileName(savePath)}.";
            string moduleDetails = string.IsNullOrWhiteSpace(moduleName)
                ? "O endereço não está dentro de um módulo carregado."
                : $"Módulo: {moduleName}\nOffset relativo: {moduleOffset}";
            MessageBox.Show(
                this,
                $"Endereço confirmado para {caption}.\n\nValor validado: {nextValue}\nEndereço: 0x{address:X16}\nPID: {processId}\n{moduleDetails}\n\nArquivo salvo em:\n{savePath}\n\nO endereço absoluto vale para esta execução; após reiniciar o jogo, localize a variável novamente.",
                "Variável localizada",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            _telemetryLocateStatus = $"Falha ao localizar {caption}: {ex.Message}";
        }
        finally
        {
            _telemetryLocateInProgress = false;
            if (!IsDisposed)
            {
                _processes.Enabled = true;
                RefreshDirectTelemetryAvailability();
                UpdateTelemetryLocateButtons();
                if (_tabs.SelectedIndex == 3)
                    RefreshCoopDxTelemetry();
            }
        }
    }

    private static int GetTelemetryWidth(TelemetryStorageType storageType) => storageType switch
    {
        TelemetryStorageType.UInt8 or TelemetryStorageType.Int8 => 1,
        TelemetryStorageType.UInt16 or TelemetryStorageType.Int16 => 2,
        TelemetryStorageType.Float32 or TelemetryStorageType.UInt32 => 4,
        _ => 4
    };

    private static string GetTelemetryStorageName(TelemetryStorageType storageType) => storageType switch
    {
        TelemetryStorageType.Float32 => "float32",
        TelemetryStorageType.UInt32 => "uint32",
        TelemetryStorageType.UInt16 => "uint16",
        TelemetryStorageType.Int16 => "int16",
        TelemetryStorageType.UInt8 => "uint8",
        TelemetryStorageType.Int8 => "int8",
        _ => "unknown"
    };

    private static bool TryBuildTelemetryPattern(
        TelemetryStorageType storageType, string rawValue,
        out TelemetryPattern pattern, out string error)
    {
        pattern = new TelemetryPattern(storageType, Array.Empty<byte>(), "");
        error = "valor inválido para o tipo nativo deste campo.";
        try
        {
            switch (storageType)
            {
                case TelemetryStorageType.Float32:
                    if (float.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
                        && float.IsFinite(f))
                    {
                        pattern = new TelemetryPattern(storageType, BitConverter.GetBytes(f),
                            f.ToString("F6", CultureInfo.InvariantCulture));
                        return true;
                    }
                    break;
                case TelemetryStorageType.UInt32:
                    if (uint.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint u32))
                    { pattern = new TelemetryPattern(storageType, BitConverter.GetBytes(u32), ""); return true; }
                    break;
                case TelemetryStorageType.UInt16:
                    if (ushort.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort u16))
                    { pattern = new TelemetryPattern(storageType, BitConverter.GetBytes(u16), ""); return true; }
                    break;
                case TelemetryStorageType.Int16:
                    if (short.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out short s16))
                    { pattern = new TelemetryPattern(storageType, BitConverter.GetBytes(s16), ""); return true; }
                    break;
                case TelemetryStorageType.UInt8:
                    if (byte.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte u8))
                    { pattern = new TelemetryPattern(storageType, new[] { u8 }, ""); return true; }
                    break;
                case TelemetryStorageType.Int8:
                    if (sbyte.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out sbyte s8))
                    { pattern = new TelemetryPattern(storageType, new[] { unchecked((byte)s8) }, ""); return true; }
                    break;
            }
        }
        catch (Exception ex) when (ex is ArgumentException || ex is OverflowException) { }
        return false;
    }

    private static bool MatchesTelemetryPattern(byte[] data, int offset, TelemetryPattern pattern)
    {
        if (pattern.StorageType == TelemetryStorageType.Float32)
        {
            float current = BitConverter.ToSingle(data, offset);
            return float.IsFinite(current)
                && string.Equals(current.ToString("F6", CultureInfo.InvariantCulture),
                    pattern.FloatRounded, StringComparison.Ordinal);
        }
        return Matches(data, offset, pattern.Bytes);
    }

    private static TelemetryAddressScanResult FindTelemetryAddresses(
        IntPtr handle, List<MemoryRegion> regions, TelemetryPattern pattern)
    {
        var addresses = new List<ulong>();
        int width = GetTelemetryWidth(pattern.StorageType);
        ulong totalRead = 0;
        bool resultLimitReached = false;
        bool readLimitReached = false;

        foreach (MemoryRegion region in regions)
        {
            ulong offset = 0;
            byte[] carry = Array.Empty<byte>();
            while (offset < region.Size && totalRead < 512UL * 1024 * 1024)
            {
                int count = (int)Math.Min((ulong)ChunkSize,
                    Math.Min(region.Size - offset, 512UL * 1024 * 1024 - totalRead));
                if (count <= 0)
                    break;

                var buffer = new byte[count];
                bool ok = ReadProcessMemory(handle,
                    new IntPtr(unchecked((long)(region.Base + offset))),
                    buffer, (UIntPtr)count, out UIntPtr bytesRead);
                int actual = (int)Math.Min((ulong)count, bytesRead.ToUInt64());

                if (actual > 0)
                {
                    var combined = new byte[carry.Length + actual];
                    if (carry.Length > 0)
                        Buffer.BlockCopy(carry, 0, combined, 0, carry.Length);
                    Buffer.BlockCopy(buffer, 0, combined, carry.Length, actual);
                    ulong combinedAddress = region.Base + offset - (ulong)carry.Length;

                    for (int i = 0; i <= combined.Length - width; i++)
                    {
                        ulong foundAddress = combinedAddress + (ulong)i;
                        if (width > 1 && foundAddress % (ulong)width != 0)
                            continue;
                        if (!MatchesTelemetryPattern(combined, i, pattern))
                            continue;

                        addresses.Add(foundAddress);
                        if (addresses.Count >= 4096)
                        {
                            resultLimitReached = true;
                            break;
                        }
                    }

                    totalRead += (ulong)actual;
                    int carryLength = ok && actual == count ? Math.Min(width - 1, combined.Length) : 0;
                    carry = new byte[carryLength];
                    if (carryLength > 0)
                        Buffer.BlockCopy(combined, combined.Length - carryLength, carry, 0, carryLength);
                }
                else
                {
                    carry = Array.Empty<byte>();
                }

                offset += (ulong)count;
                if (resultLimitReached)
                    break;
            }

            if (resultLimitReached)
                break;
            if (totalRead >= 512UL * 1024 * 1024)
            {
                readLimitReached = true;
                break;
            }
        }

        return new TelemetryAddressScanResult(addresses, totalRead, resultLimitReached, readLimitReached);
    }

    private static List<ulong> ConfirmTelemetryAddresses(
        IntPtr handle, List<ulong> candidates, TelemetryPattern nextPattern)
    {
        var confirmed = new List<ulong>();
        int width = GetTelemetryWidth(nextPattern.StorageType);
        foreach (ulong address in candidates)
        {
            var current = new byte[width];
            bool ok = ReadProcessMemory(handle,
                new IntPtr(unchecked((long)address)),
                current, (UIntPtr)width, out UIntPtr bytesRead);
            if (ok && bytesRead.ToUInt64() == (ulong)width
                && MatchesTelemetryPattern(current, 0, nextPattern))
                confirmed.Add(address);
        }
        return confirmed;
    }

    private void LoadSavedTelemetryValues()
    {
        if (!File.Exists(SavedTelemetryValuesFilePath))
            return;

        try
        {
            List<SavedTelemetryValue> saved =
                JsonSerializer.Deserialize<List<SavedTelemetryValue>>(File.ReadAllText(SavedTelemetryValuesFilePath))
                ?? new List<SavedTelemetryValue>();
            foreach (SavedTelemetryValue item in saved)
            {
                if (!string.IsNullOrWhiteSpace(item.Key)
                    && TelemetryFieldDefinitions.ContainsKey(item.Key))
                    _savedTelemetryValues[item.Key] = item;
            }
        }
        catch (Exception ex)
        {
            _telemetryLocateStatus = "Não foi possível carregar a lista de valores salvos: " + ex.Message;
        }
    }

    private void PersistSavedTelemetryValues()
    {
        Directory.CreateDirectory(_userDataFolder);
        string temporaryPath = SavedTelemetryValuesFilePath + ".tmp";
        try
        {
            SavedTelemetryValue[] saved = _savedTelemetryValues.Values
                .OrderBy(item => item.Caption, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
            File.WriteAllText(temporaryPath,
                JsonSerializer.Serialize(saved, new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));
            File.Move(temporaryPath, SavedTelemetryValuesFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private static int GetTelemetryScanTypeIndex(TelemetryStorageType storageType) => storageType switch
    {
        TelemetryStorageType.UInt8 => 0,
        TelemetryStorageType.UInt16 => 1,
        TelemetryStorageType.UInt32 => 2,
        TelemetryStorageType.Float32 => 4,
        TelemetryStorageType.Int8 => 6,
        TelemetryStorageType.Int16 => 7,
        _ => -1
    };

    private bool CanReadSavedTelemetryField(string key)
    {
        if (!_savedTelemetryValues.TryGetValue(key, out SavedTelemetryValue? saved)
            || !TelemetryFieldDefinitions.TryGetValue(key, out TelemetryFieldDefinition? definition)
            || !_resolvedTelemetryAddresses.TryGetValue(key, out ulong address)
            || _processHandle == IntPtr.Zero || _selectedPid <= 0
            || !string.Equals(saved.StorageType, GetTelemetryStorageName(definition.StorageType),
                StringComparison.OrdinalIgnoreCase))
            return false;

        int width = GetTelemetryWidth(definition.StorageType);
        var bytes = new byte[width];
        bool ok = ReadProcessMemory(_processHandle,
            new IntPtr(unchecked((long)address)), bytes, (UIntPtr)width, out UIntPtr bytesRead);
        return ok && bytesRead.ToUInt64() == (ulong)width;
    }

    private bool TryGetValidatedTelemetryField(
        string key, out ulong address, out byte[] currentBytes, out string currentValue, out string error)
    {
        address = 0;
        currentBytes = Array.Empty<byte>();
        currentValue = "";
        error = "";

        if (!TelemetryFieldDefinitions.TryGetValue(key, out TelemetryFieldDefinition? definition)
            || !_resolvedTelemetryAddresses.TryGetValue(key, out address))
        {
            error = "O endereço desta variável ainda não está mapeado. Use Localizar com o mod ativo e salve a variável primeiro.";
            return false;
        }

        if (_processHandle == IntPtr.Zero || _selectedPid <= 0)
        {
            error = "Conecte ao processo SM64CoopDX antes de salvar ou editar uma variável.";
            return false;
        }

        int width = GetTelemetryWidth(definition.StorageType);
        currentBytes = new byte[width];
        bool readOk = ReadProcessMemory(_processHandle,
            new IntPtr(unchecked((long)address)), currentBytes, (UIntPtr)width, out UIntPtr bytesRead);
        if (!readOk || bytesRead.ToUInt64() != (ulong)width)
        {
            error = $"O endereço salvo 0x{address:X16} não está legível neste processo. Reative o mod para localizar a variável novamente. Erro Win32: {Marshal.GetLastWin32Error()}.";
            currentBytes = Array.Empty<byte>();
            return false;
        }

        string? telemetryValue = null;
        bool fresh = _telemetryFrame >= 0
            && DateTime.UtcNow - _telemetryLastWriteUtc <= TimeSpan.FromSeconds(3)
            && _telemetryRawValues.TryGetValue(key, out telemetryValue);

        if (fresh)
        {
            if (!TryBuildTelemetryPattern(definition.StorageType, telemetryValue!,
                out TelemetryPattern pattern, out string patternError))
            {
                error = "Não foi possível validar o valor recebido do Lua: " + patternError;
                currentBytes = Array.Empty<byte>();
                return false;
            }

            if (!MatchesTelemetryPattern(currentBytes, 0, pattern))
            {
                error = "O valor da memória não coincide com a telemetria recente. Nenhuma alteração foi feita; aguarde a próxima amostra e tente novamente.";
                currentBytes = Array.Empty<byte>();
                return false;
            }
        }
        else
        {
            // Without the bridge, permit editing only for variables previously
            // saved by the user. The persisted address is still checked with
            // ReadProcessMemory, but the live Lua signature cannot be verified.
            if (!_savedTelemetryValues.TryGetValue(key, out SavedTelemetryValue? saved)
                || !string.Equals(saved.StorageType, GetTelemetryStorageName(definition.StorageType),
                    StringComparison.OrdinalIgnoreCase))
            {
                error = "Sem telemetria ativa, somente variáveis previamente salvas podem ser editadas. Reative o mod para salvar esta variável.";
                currentBytes = Array.Empty<byte>();
                return false;
            }
        }

        int typeIndex = GetTelemetryScanTypeIndex(definition.StorageType);
        if (typeIndex < 0)
        {
            error = "Tipo desta variável não pode ser editado.";
            currentBytes = Array.Empty<byte>();
            return false;
        }

        currentValue = FormatValue(currentBytes, 0, typeIndex);
        return true;
    }

    private void ToggleFreezeTelemetryVariable(string key, string caption)
    {
        if (_frozenTelemetryValues.ContainsKey(key))
        {
            StopFrozenTelemetryValue(key, "Congelamento encerrado pelo usuário.");
            return;
        }

        FreezeTelemetryVariable(key, caption);
    }

    private void FreezeTelemetryVariable(string key, string caption)
    {
        if (!TryGetValidatedTelemetryField(key, out ulong address, out _, out string currentValue, out string error))
        {
            MessageBox.Show(this, error, "Não foi possível congelar", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!_allowMemoryEdits.Checked)
        {
            MessageBox.Show(this,
                "Para congelar uma variável, primeiro habilite Permitir edição. O aviso de risco continuará sendo exibido.",
                "Edição desabilitada", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool bridgeFresh = _telemetryFrame >= 0
            && DateTime.UtcNow - _telemetryLastWriteUtc <= TimeSpan.FromSeconds(3)
            && _telemetryRawValues.ContainsKey(key);
        if (!bridgeFresh)
        {
            DialogResult continueWithoutBridge = MessageBox.Show(
                this,
                "A telemetria do CoopDX Memory Bridge não está ativa. O congelamento usará o endereço salvo que ainda pode ser lido neste processo. Sem o mod, o Launcher não consegue confirmar ao vivo que o endereço continua representando o mesmo campo.\n\nUse somente em um teste local/offline e não em partidas multiplayer. Deseja continuar?",
                "Congelar variável salva sem o mod",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (continueWithoutBridge != DialogResult.Yes)
                return;
        }

        DialogResult freezeConsent = MessageBox.Show(
            this,
            $"Congelar {caption} no valor escolhido?\n\nEnquanto estiver ativo, o Launcher reaplicará esse valor ao processo atual a cada 100 ms. Isso pode interferir na lógica do jogo. Use apenas em testes locais/offline, nunca para interferir em partidas multiplayer.\n\nDeseja continuar?",
            "Confirmar congelamento",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);
        if (freezeConsent != DialogResult.Yes)
            return;

        TelemetryFieldDefinition definition = TelemetryFieldDefinitions[key];
        int typeIndex = GetTelemetryScanTypeIndex(definition.StorageType);
        string? writtenValue = EditMemoryValue(address, typeIndex, currentValue);
        if (writtenValue is null)
            return;

        if (!TryGetSearchBytes(writtenValue, typeIndex, out byte[] frozenBytes, out _, out string parseError))
        {
            MessageBox.Show(this, parseError, "Valor inválido", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (_savedTelemetryValues.TryGetValue(key, out SavedTelemetryValue? previousSaved))
        {
            _savedTelemetryValues[key] = previousSaved with
            {
                Value = writtenValue,
                SavedAtUtc = DateTime.UtcNow
            };
            try
            {
                PersistSavedTelemetryValues();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    "O valor foi aplicado e será congelado, mas não foi possível atualizar o arquivo de salvos.\\n" + ex.Message,
                    "Aviso ao atualizar salvo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        _frozenTelemetryValues[key] = new FrozenTelemetryValue(
            key, caption, address, frozenBytes, _selectedPid, writtenValue);
        _freezeTimer.Start();
        _telemetryLocateStatus = $"{caption}: congelada em {writtenValue}.";
        UpdateTelemetryLocateButtons();
        _telemetryStatus.Text = $"CONGELADA • {caption} = {writtenValue} • PID {_selectedPid}";
    }

    private void StopFrozenTelemetryValue(string key, string reason)
    {
        if (!_frozenTelemetryValues.Remove(key, out FrozenTelemetryValue? frozen))
            return;

        if (_frozenTelemetryValues.Count == 0)
            _freezeTimer.Stop();

        _telemetryLocateStatus = $"{frozen.Caption}: {reason}";
        UpdateTelemetryLocateButtons();
        _telemetryStatus.Text = $"{reason} ({frozen.Caption}).";
    }

    private void ClearFrozenTelemetryValues(string reason)
    {
        if (_frozenTelemetryValues.Count == 0)
        {
            _freezeTimer.Stop();
            return;
        }

        string captions = string.Join(", ", _frozenTelemetryValues.Values.Select(item => item.Caption));
        _frozenTelemetryValues.Clear();
        _freezeTimer.Stop();
        _telemetryLocateStatus = reason;
        UpdateTelemetryLocateButtons();
        _telemetryStatus.Text = $"{reason} {captions}";
    }

    private void ApplyFrozenTelemetryValues()
    {
        if (_frozenTelemetryValues.Count == 0)
        {
            _freezeTimer.Stop();
            return;
        }

        if (!_allowMemoryEdits.Checked || _processHandle == IntPtr.Zero || _selectedPid <= 0)
        {
            ClearFrozenTelemetryValues("Congelamento interrompido: o processo não está mais aberto para escrita.");
            return;
        }

        foreach (FrozenTelemetryValue frozen in _frozenTelemetryValues.Values.ToArray())
        {
            if (frozen.ProcessId != _selectedPid)
            {
                StopFrozenTelemetryValue(frozen.Key, "Congelamento interrompido porque o processo mudou.");
                continue;
            }

            var probe = new byte[frozen.Bytes.Length];
            bool readable = ReadProcessMemory(_processHandle,
                new IntPtr(unchecked((long)frozen.Address)),
                probe, (UIntPtr)probe.Length, out UIntPtr bytesRead);
            if (!readable || bytesRead.ToUInt64() != (ulong)probe.Length)
            {
                StopFrozenTelemetryValue(frozen.Key, "Congelamento interrompido: o endereço deixou de ser legível.");
                continue;
            }

            bool written = WriteProcessMemory(_processHandle,
                new IntPtr(unchecked((long)frozen.Address)),
                frozen.Bytes, (UIntPtr)frozen.Bytes.Length, out UIntPtr bytesWritten);
            if (!written || bytesWritten.ToUInt64() != (ulong)frozen.Bytes.Length)
            {
                int win32Error = Marshal.GetLastWin32Error();
                StopFrozenTelemetryValue(frozen.Key,
                    $"Congelamento interrompido por falha de gravação (Win32 {win32Error}).");
            }
        }
    }

    private void SaveOrEditTelemetryValue(string key, string caption)
    {
        if (_savedTelemetryValues.ContainsKey(key))
            EditSavedTelemetryValue(key, caption);
        else
            SaveTelemetryValue(key, caption);
    }

    private void SaveTelemetryValue(string key, string caption)
    {
        if (!TryGetValidatedTelemetryField(key, out ulong address, out _, out string currentValue, out string error))
        {
            MessageBox.Show(this, error, "Não foi possível salvar", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        TelemetryFieldDefinition definition = TelemetryFieldDefinitions[key];
        _savedTelemetryValues[key] = new SavedTelemetryValue(
            key, caption, currentValue, GetTelemetryStorageName(definition.StorageType), DateTime.UtcNow);
        try
        {
            PersistSavedTelemetryValues();
        }
        catch (Exception ex)
        {
            _savedTelemetryValues.Remove(key);
            MessageBox.Show(this, "Não foi possível gravar a lista de valores salvos.\n" + ex.Message,
                "Falha ao salvar", MessageBoxButtons.OK, MessageBoxIcon.Error);
            UpdateTelemetryLocateButtons();
            return;
        }

        _telemetryLocateStatus = $"{caption}: valor salvo para edição posterior (atual: {currentValue}).";
        UpdateTelemetryLocateButtons();
        MessageBox.Show(this,
            $"Variável salva: {caption}\nValor registrado: {currentValue}\nEndereço validado: 0x{address:X16}\n\nO valor do jogo ainda não foi alterado. Clique em Editar para abrir o editor; a gravação exigirá Permitir edição e confirmação.",
            "Valor salvo", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void EditSavedTelemetryValue(string key, string caption)
    {
        if (!TryGetValidatedTelemetryField(key, out ulong address, out _, out string currentValue, out string error))
        {
            MessageBox.Show(this, error, "Não foi possível editar", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!_allowMemoryEdits.Checked)
        {
            MessageBox.Show(this,
                "Para gravar o novo valor no jogo, primeiro marque Permitir edição. O Launcher exibirá o aviso de risco antes de habilitar a escrita.",
                "Edição desabilitada", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool bridgeFresh = _telemetryFrame >= 0
            && DateTime.UtcNow - _telemetryLastWriteUtc <= TimeSpan.FromSeconds(3)
            && _telemetryRawValues.ContainsKey(key);
        if (!bridgeFresh)
        {
            DialogResult continueWithoutBridge = MessageBox.Show(
                this,
                "A telemetria do CoopDX Memory Bridge não está ativa. O endereço será usado somente porque esta variável foi salva anteriormente e ainda pode ser lido neste processo.\n\nSem o mod, o Launcher não consegue confirmar que o endereço continua representando o mesmo campo. Continue apenas se você reconhece o processo e está testando em um ambiente privado/autorizado.",
                "Editar variável salva sem o mod",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (continueWithoutBridge != DialogResult.Yes)
                return;
        }

        TelemetryFieldDefinition definition = TelemetryFieldDefinitions[key];
        int typeIndex = GetTelemetryScanTypeIndex(definition.StorageType);
        string? writtenValue = EditMemoryValue(address, typeIndex, currentValue);
        if (writtenValue is null)
            return;

        SavedTelemetryValue previous = _savedTelemetryValues[key];
        _savedTelemetryValues[key] = previous with
        {
            Value = writtenValue,
            SavedAtUtc = DateTime.UtcNow
        };
        try
        {
            PersistSavedTelemetryValues();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "O jogo recebeu a gravação, mas não foi possível atualizar o valor registrado no arquivo de salvos.\n" + ex.Message,
                "Aviso ao atualizar salvo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        if (TryGetSearchBytes(writtenValue, typeIndex, out byte[] writtenBytes, out _, out _))
        {
            SetTelemetryValue(key, FormatDirectTelemetryValue(key, definition.StorageType, writtenBytes));
            if (_frozenTelemetryValues.TryGetValue(key, out FrozenTelemetryValue? activeFreeze))
            {
                _frozenTelemetryValues[key] = activeFreeze with
                {
                    Bytes = (byte[])writtenBytes.Clone(),
                    DisplayValue = writtenValue
                };
            }
        }
        _telemetryLocateStatus = $"{caption}: valor gravado em 0x{address:X16}.";
        RefreshTelemetryMemoryHealth();
    }

    private List<SavedTelemetryAddress> ReadSavedTelemetryAddressFile()
    {
        string sourcePath = File.Exists(TelemetryAddressFilePath)
            ? TelemetryAddressFilePath
            : LegacyTelemetryAddressFilePath;
        if (!File.Exists(sourcePath))
            return new List<SavedTelemetryAddress>();

        try
        {
            return JsonSerializer.Deserialize<List<SavedTelemetryAddress>>(File.ReadAllText(sourcePath))
                ?? new List<SavedTelemetryAddress>();
        }
        catch (Exception ex)
        {
            throw new InvalidDataException(
                "O arquivo de endereços salvos está inválido. Ele foi preservado e não será sobrescrito.", ex);
        }
    }

    private Dictionary<string, ulong> ResolveSavedTelemetryAddresses(
        List<SavedTelemetryAddress> saved, int processId)
    {
        var resolved = new Dictionary<string, ulong>(StringComparer.Ordinal);
        var byKey = new Dictionary<string, SavedTelemetryAddress>(StringComparer.Ordinal);
        foreach (SavedTelemetryAddress entry in saved)
        {
            if (!string.IsNullOrWhiteSpace(entry.Key))
                byKey[entry.Key] = entry;
        }

        var moduleBases = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using Process process = Process.GetProcessById(processId);
            foreach (ProcessModule module in process.Modules)
            {
                if (!string.IsNullOrWhiteSpace(module.ModuleName))
                    moduleBases[module.ModuleName] = unchecked((ulong)module.BaseAddress.ToInt64());
            }
        }
        catch
        {
            // Same-process absolute addresses may still be usable when module enumeration is unavailable.
        }

        foreach (var definition in TelemetryFieldDefinitions)
        {
            if (!byKey.TryGetValue(definition.Key, out SavedTelemetryAddress? entry)
                || !string.Equals(entry.StorageType, GetTelemetryStorageName(definition.Value.StorageType),
                    StringComparison.OrdinalIgnoreCase))
                continue;

            if (entry.ProcessId == processId)
            {
                string rawAddress = entry.Address.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    ? entry.Address[2..] : entry.Address;
                if (ulong.TryParse(rawAddress, NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out ulong absoluteAddress))
                    resolved[definition.Key] = absoluteAddress;
                continue;
            }

            if (string.IsNullOrWhiteSpace(entry.ModuleName)
                || string.IsNullOrWhiteSpace(entry.ModuleOffset)
                || !moduleBases.TryGetValue(entry.ModuleName, out ulong moduleBase))
                continue;

            string rawOffset = entry.ModuleOffset.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? entry.ModuleOffset[2..] : entry.ModuleOffset;
            if (ulong.TryParse(rawOffset, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out ulong moduleOffset)
                && moduleBase <= ulong.MaxValue - moduleOffset)
                resolved[definition.Key] = moduleBase + moduleOffset;
        }

        return resolved;
    }

    private void RefreshDirectTelemetryAvailability()
    {
        _savedTelemetryAddresses.Clear();
        _resolvedTelemetryAddresses.Clear();
        int savedCount = 0;

        try
        {
            if (_processHandle != IntPtr.Zero && _selectedPid > 0)
            {
                List<SavedTelemetryAddress> saved = ReadSavedTelemetryAddressFile();
                foreach (SavedTelemetryAddress entry in saved)
                {
                    if (!string.IsNullOrWhiteSpace(entry.Key))
                        _savedTelemetryAddresses[entry.Key] = entry;
                }

                Dictionary<string, ulong> resolved =
                    ResolveSavedTelemetryAddresses(saved, _selectedPid);
                foreach (var entry in resolved)
                    _resolvedTelemetryAddresses[entry.Key] = entry.Value;
                savedCount = _resolvedTelemetryAddresses.Count;
            }
        }
        catch (Exception ex)
        {
            _telemetryLocateStatus = "Não foi possível carregar os endereços: " + ex.Message;
        }

        bool hasSavedAddresses = savedCount > 0;
        _telemetryAddressCount.Text =
            $"Endereços disponíveis: {savedCount}/{TelemetryFieldDefinitions.Count}";
        _telemetryDirectRead.Enabled = hasSavedAddresses && _processHandle != IntPtr.Zero
            && !_telemetryLocateInProgress;

        if (_telemetryDirectRead.Checked && !_telemetryDirectRead.Enabled)
        {
            _updatingDirectTelemetryToggle = true;
            _telemetryDirectRead.Checked = false;
            _updatingDirectTelemetryToggle = false;
            _telemetryLocateStatus =
                "A leitura direta foi desativada porque nenhum endereço salvo está disponível para este processo.";
        }
    }

    private void RefreshTelemetryMemoryHealth()
    {
        if (_processHandle == IntPtr.Zero || _selectedPid <= 0)
        {
            foreach (string key in TelemetryFieldDefinitions.Keys)
                ApplyTelemetryHealth(key, false, false);
            return;
        }

        DateTime now = DateTime.UtcNow;
        foreach (var definition in TelemetryFieldDefinitions)
        {
            string key = definition.Key;
            if (!_resolvedTelemetryAddresses.TryGetValue(key, out ulong address))
            {
                _telemetryLastReadBytes.Remove(key);
                _telemetryLastChangedUtc.Remove(key);
                ApplyTelemetryHealth(key, false, false);
                continue;
            }

            int width = GetTelemetryWidth(definition.Value.StorageType);
            var bytes = new byte[width];
            bool ok = ReadProcessMemory(_processHandle,
                new IntPtr(unchecked((long)address)),
                bytes, (UIntPtr)width, out UIntPtr bytesRead);
            if (!ok || bytesRead.ToUInt64() != (ulong)width)
            {
                _telemetryLastReadBytes.Remove(key);
                _telemetryLastChangedUtc.Remove(key);
                ApplyTelemetryHealth(key, false, false);
                continue;
            }

            bool changed = !_telemetryLastReadBytes.TryGetValue(key, out byte[]? previous)
                || !previous.AsSpan().SequenceEqual(bytes);
            if (changed)
            {
                _telemetryLastReadBytes[key] = (byte[])bytes.Clone();
                _telemetryLastChangedUtc[key] = previous is null
                    ? DateTime.MinValue
                    : now;
            }

            bool functioning = _telemetryLastChangedUtc.TryGetValue(key, out DateTime lastChange)
                && lastChange != DateTime.MinValue
                && now - lastChange <= TimeSpan.FromSeconds(10);
            ApplyTelemetryHealth(key, true, functioning);
        }
    }

    private void ApplyTelemetryHealth(string key, bool mapped, bool functioning)
    {
        if (!_telemetryMappedLabels.TryGetValue(key, out Label? mappedLabel)
            || !_telemetryFunctioningLabels.TryGetValue(key, out Label? functioningLabel)
            || !_telemetryStatusRows.TryGetValue(key, out Control[]? row))
            return;

        mappedLabel.Text = mapped ? "Mapeada" : "Não mapeada";
        mappedLabel.ForeColor = mapped
            ? Color.FromArgb(125, 245, 155)
            : Color.FromArgb(255, 120, 120);

        functioningLabel.Text = functioning ? "Mudou recentemente" : "Sem mudança recente";
        functioningLabel.ForeColor = functioning
            ? Color.FromArgb(125, 245, 155)
            : mapped ? Color.FromArgb(255, 211, 92) : Color.FromArgb(255, 120, 120);

        Color background = mapped && functioning
            ? TelemetryRowGreen
            : mapped || functioning ? TelemetryRowYellow : TelemetryRowRed;

        foreach (Control control in row)
            control.BackColor = background;

        if (_telemetryActionButtons.TryGetValue(key, out Button? actionsButton))
        {
            actionsButton.BackColor = background;
            actionsButton.FlatAppearance.MouseOverBackColor = ControlPaint.Light(background, 0.12f);
        }
    }

    private void RefreshCoopDxDirectMemory()
    {
        RefreshTelemetryMemoryHealth();
        if (_processHandle == IntPtr.Zero || _selectedPid <= 0)
        {
            _telemetryStatus.Text = "Conecte ao processo SM64CoopDX para ler a memória diretamente.";
            return;
        }

        int readCount = 0;
        int failedCount = 0;
        foreach (var definition in TelemetryFieldDefinitions)
        {
            if (!_resolvedTelemetryAddresses.TryGetValue(definition.Key, out ulong address))
            {
                failedCount++;
                SetTelemetryValue(definition.Key, "—");
                continue;
            }

            int width = GetTelemetryWidth(definition.Value.StorageType);
            var bytes = new byte[width];
            bool ok = ReadProcessMemory(_processHandle,
                new IntPtr(unchecked((long)address)),
                bytes, (UIntPtr)width, out UIntPtr bytesRead);
            if (!ok || bytesRead.ToUInt64() != (ulong)width)
            {
                failedCount++;
                SetTelemetryValue(definition.Key, "—");
                continue;
            }

            readCount++;
            string value = FormatDirectTelemetryValue(definition.Key,
                definition.Value.StorageType, bytes);
            SetTelemetryValue(definition.Key, value);
            if (_telemetryValueLabels.TryGetValue(definition.Key, out Label? label))
                _telemetryToolTip.SetToolTip(label, $"Endereço: 0x{address:X16}");
            if (_telemetryActionButtons.TryGetValue(definition.Key, out Button? actionsButton))
                _telemetryToolTip.SetToolTip(actionsButton, $"Endereço atual: 0x{address:X16}");
        }

        SetTelemetryValue("frame", "Memória direta");
        string failureText = failedCount == 0 ? "" : $" • {failedCount} leitura(s) falharam";
        _telemetryStatus.Text =
            $"LEITURA DIRETA • PID {_selectedPid} • {readCount}/{TelemetryFieldDefinitions.Count} variáveis lidas{failureText}";
    }

    private static string FormatDirectTelemetryValue(
        string key, TelemetryStorageType storageType, byte[] bytes)
    {
        switch (storageType)
        {
            case TelemetryStorageType.Float32:
                float single = BitConverter.ToSingle(bytes, 0);
                return float.IsFinite(single)
                    ? single.ToString("0.000", CultureInfo.InvariantCulture) : "—";
            case TelemetryStorageType.UInt32:
                uint unsigned32 = BitConverter.ToUInt32(bytes, 0);
                if (key == "action" || key == "previousAction")
                    return MarioActionNames.GetName(unsigned32) + "  (0x"
                        + unsigned32.ToString("X8", CultureInfo.InvariantCulture) + ")";
                return key == "flags" || key == "input" || key == "collidedObjectTypes"
                    ? "0x" + unsigned32.ToString("X8", CultureInfo.InvariantCulture)
                    : unsigned32.ToString(CultureInfo.InvariantCulture);
            case TelemetryStorageType.UInt16:
                return BitConverter.ToUInt16(bytes, 0).ToString(CultureInfo.InvariantCulture);
            case TelemetryStorageType.Int16:
                return BitConverter.ToInt16(bytes, 0).ToString(CultureInfo.InvariantCulture);
            case TelemetryStorageType.UInt8:
                byte unsigned8 = bytes[0];
                return key == "freeze" ? (unsigned8 == 1 ? "Sim" : "Não")
                    : unsigned8.ToString(CultureInfo.InvariantCulture);
            case TelemetryStorageType.Int8:
                return unchecked((sbyte)bytes[0]).ToString(CultureInfo.InvariantCulture);
            default:
                return "—";
        }
    }

    private string SaveTelemetryAddress(
        string key, string caption, ulong address, string value,
        TelemetryStorageType storageType, int processId)
    {
        string path = TelemetryAddressFilePath;
        Directory.CreateDirectory(_userDataFolder);

        List<SavedTelemetryAddress> saved = ReadSavedTelemetryAddressFile();
        (string moduleName, string moduleOffset) = FindContainingModule(processId, address);
        saved.RemoveAll(item => string.Equals(item.Key, key, StringComparison.Ordinal));
        saved.Add(new SavedTelemetryAddress(
            key, caption, $"0x{address:X16}", value, GetTelemetryStorageName(storageType),
            processId, "sm64coopdx.exe", DateTime.UtcNow, moduleName, moduleOffset));
        File.WriteAllText(path, JsonSerializer.Serialize(saved,
            new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        _telemetryLastReadBytes.Remove(key);
        _telemetryLastChangedUtc.Remove(key);
        RefreshDirectTelemetryAvailability();
        return path;
    }

    private static (string ModuleName, string ModuleOffset) FindContainingModule(int processId, ulong address)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            foreach (ProcessModule module in process.Modules)
            {
                ulong moduleBase = unchecked((ulong)module.BaseAddress.ToInt64());
                ulong moduleEnd = moduleBase + (ulong)Math.Max(0, module.ModuleMemorySize);
                if (address >= moduleBase && address < moduleEnd)
                    return (module.ModuleName ?? "", $"0x{address - moduleBase:X}");
            }
        }
        catch { }
        return ("", "");
    }

    private static string TelemetryNumber(string[] values, int index)
    {
        return double.TryParse(values[index], NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            && double.IsFinite(number)
            ? number.ToString("0.000", CultureInfo.InvariantCulture)
            : "—";
    }

    private static string FormatTelemetryHex(string value)
    {
        return uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint number)
            ? "0x" + number.ToString("X8", CultureInfo.InvariantCulture)
            : value;
    }

    private static TabPage NewTab(string title) => new(title)
    {
        BackColor = Color.FromArgb(15, 24, 18),
        ForeColor = Color.FromArgb(220, 239, 225),
        Padding = new Padding(2)
    };

    private static Label StyledLabel(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = Color.FromArgb(190, 216, 198),
        Margin = new Padding(4, 7, 5, 0)
    };

    private static Button StyledButton(string text, int width)
    {
        var button = new Button { Text = text };
        StyleButton(button, width);
        return button;
    }

    private static void StyleButton(Button button, int width)
    {
        button.Width = width;
        button.Height = 30;
        button.FlatStyle = FlatStyle.Flat;
        button.BackColor = Color.FromArgb(24, 55, 35);
        button.ForeColor = Color.FromArgb(220, 245, 226);
        button.Margin = new Padding(4, 0, 4, 0);
        button.FlatAppearance.BorderColor = Color.FromArgb(48, 150, 83);
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(33, 83, 49);
    }

    private sealed class MemoryActionColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(17, 28, 21);
        public override Color MenuBorder => Color.FromArgb(53, 82, 61);
        public override Color MenuItemSelected => Color.FromArgb(35, 69, 47);
        public override Color MenuItemBorder => Color.FromArgb(60, 112, 76);
        public override Color MenuItemPressedGradientBegin => Color.FromArgb(31, 76, 47);
        public override Color MenuItemPressedGradientEnd => Color.FromArgb(31, 76, 47);
        public override Color ImageMarginGradientBegin => Color.FromArgb(17, 28, 21);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(17, 28, 21);
        public override Color ImageMarginGradientEnd => Color.FromArgb(17, 28, 21);
    }

    private static ContextMenuStrip CreateActionsMenu(string heading)
    {
        var menu = new ContextMenuStrip
        {
            BackColor = Color.FromArgb(17, 28, 21),
            ForeColor = Color.FromArgb(224, 240, 227),
            Padding = new Padding(6),
            ShowImageMargin = false,
            Font = new Font("Segoe UI", 9F),
            Renderer = new ToolStripProfessionalRenderer(new MemoryActionColorTable())
        };
        menu.Items.Add(new ToolStripLabel(heading)
        {
            ForeColor = Color.FromArgb(116, 222, 151),
            Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold),
            Padding = new Padding(9, 5, 9, 7)
        });
        menu.Items.Add(new ToolStripSeparator());
        return menu;
    }

    private static ToolStripMenuItem AddActionMenuItem(
        ContextMenuStrip menu, string text, EventHandler onClick, bool enabled = true)
    {
        var item = new ToolStripMenuItem(text)
        {
            Enabled = enabled,
            ForeColor = Color.FromArgb(224, 240, 227),
            Padding = new Padding(10, 7, 10, 7),
            Font = new Font("Segoe UI", 9F)
        };
        item.Click += onClick;
        menu.Items.Add(item);
        return item;
    }

    private static Button StyledActionsButton(ContextMenuStrip menu, int width = 104)
    {
        var button = StyledButton("Ações  ▾", width);
        button.Font = new Font("Segoe UI Semibold", 8.5F, FontStyle.Bold);
        button.Height = 32;
        button.ContextMenuStrip = menu;
        button.Click += (_, _) => menu.Show(button, new Point(0, button.Height));
        return button;
    }

    private void UpdateMemoryModeUi()
    {
        if (_editMemoryModeAction is not null)
        {
            _editMemoryModeAction.Enabled = _allowMemoryEdits.Enabled;
            if (_editMemoryModeAction.Checked != _allowMemoryEdits.Checked)
                _editMemoryModeAction.Checked = _allowMemoryEdits.Checked;
        }

        if (_selectedPid <= 0 || _processHandle == IntPtr.Zero)
        {
            _memoryModeIndicator.Text = "SEM PROCESSO";
            _memoryModeIndicator.ForeColor = Color.FromArgb(170, 181, 174);
            _memoryModeIndicator.BackColor = Color.FromArgb(28, 38, 31);
        }
        else if (_allowMemoryEdits.Checked)
        {
            _memoryModeIndicator.Text = "EDIÇÃO ATIVA";
            _memoryModeIndicator.ForeColor = Color.FromArgb(255, 213, 151);
            _memoryModeIndicator.BackColor = Color.FromArgb(71, 52, 27);
        }
        else
        {
            _memoryModeIndicator.Text = "SOMENTE LEITURA";
            _memoryModeIndicator.ForeColor = Color.FromArgb(145, 224, 171);
            _memoryModeIndicator.BackColor = Color.FromArgb(24, 58, 38);
        }
    }

    private void UpdateScanActionStates()
    {
        bool available = !_scanInProgress;
        _firstScanAction.Enabled = available;
        _newScanAction.Enabled = available;
        _nextScanAction.Enabled = available && _candidates.Count > 0;
        _editSelectedScanResultAction.Enabled = available
            && _results.SelectedItem is ScanResult
            && _allowMemoryEdits.Checked;
    }

    private static void StyleControl(Control control)
    {
        control.BackColor = Color.FromArgb(8, 16, 11);
        control.ForeColor = Color.FromArgb(220, 239, 225);
        control.Font = new Font("Consolas", 9F);
    }

    private void RefreshProcesses()
    {
        int previous = _selectedPid;
        _processes.Items.Clear();
        foreach (Process process in Process.GetProcessesByName("sm64coopdx"))
        {
            try
            {
                if (!process.HasExited)
                    _processes.Items.Add(new ProcessItem(process.Id, process.MainWindowTitle));
            }
            catch { }
            finally { process.Dispose(); }
        }

        if (_processes.Items.Count == 0)
        {
            ClearFrozenTelemetryValues("Congelamento encerrado porque o SM64CoopDX foi fechado.");
            CloseProcessHandle();
            _selectedPid = 0;
            SetEditToggle(false);
            _allowMemoryEdits.Enabled = false;
            UpdateMemoryModeUi();
            RefreshDirectTelemetryAvailability();
            _status.Text = "Nenhum processo sm64coopdx.exe encontrado.";
            _scanStatus.Text = "Abra o SM64CoopDX e clique em Atualizar.";
            _memoryText.Clear();
            _regions.Items.Clear();
            _knownRegions.Clear();
            ResetScan();
            return;
        }

        int index = 0;
        for (int i = 0; i < _processes.Items.Count; i++)
            if (_processes.Items[i] is ProcessItem item && item.Id == previous) index = i;
        _processes.SelectedIndex = index;
    }

    private void SelectProcess()
    {
        if (_processes.SelectedItem is not ProcessItem item) return;
        ClearFrozenTelemetryValues("Congelamento encerrado porque o processo foi alterado.");
        CloseProcessHandle();
        _selectedPid = item.Id;
        _telemetryFrame = -1;
        _telemetryMarioStateBaseAddress = 0;
        _telemetryMappedBaseAddress = 0;
        _telemetryLastWriteUtc = DateTime.MinValue;
        _telemetryRawValues.Clear();
        _telemetryLastReadBytes.Clear();
        _telemetryLastChangedUtc.Clear();
        foreach (string key in TelemetryFieldDefinitions.Keys)
            ApplyTelemetryHealth(key, false, false);
        _telemetryLocateStatus = "";
        foreach (ToolStripMenuItem locateAction in _telemetryLocateActions.Values)
            locateAction.Text = "⌕  Localizar endereço";
        _processHandle = OpenProcess(GetRequestedProcessAccess(), false, item.Id);
        _allowMemoryEdits.Enabled = _processHandle != IntPtr.Zero;
        UpdateMemoryModeUi();
        RefreshDirectTelemetryAvailability();
        _regions.Items.Clear();
        _knownRegions.Clear();
        _memoryText.Clear();
        ResetScan();
        _status.Text = _processHandle == IntPtr.Zero
            ? $"Não foi possível abrir PID {item.Id}. Erro Win32: {Marshal.GetLastWin32Error()}."
            : _allowMemoryEdits.Checked
                ? $"Conectado ao PID {item.Id} com edição habilitada. Altere somente em testes locais."
                : $"Conectado ao PID {item.Id} em modo de leitura. Ative Permitir edição para gravar valores.";
        _scanStatus.Text = _processHandle == IntPtr.Zero ? "Falha ao conectar ao processo." : "Processo conectado. Faça uma primeira varredura.";
    }

    private void ScanRegions()
    {
        if (_processHandle == IntPtr.Zero || _scanInProgress) return;
        _regions.Items.Clear();
        _knownRegions.Clear();
        ulong address = 0;
        ulong maxAddress = IntPtr.Size == 8 ? 0x00007FFFFFFEFFFFUL : 0x7FFEFFFFUL;
        int mbiSize = Marshal.SizeOf<MemoryBasicInformation>();

        while (address < maxAddress && _knownRegions.Count < 20000)
        {
            UIntPtr queried = VirtualQueryEx(_processHandle, new IntPtr(unchecked((long)address)),
                out MemoryBasicInformation info, (UIntPtr)mbiSize);
            if (queried == UIntPtr.Zero) break;
            ulong baseAddress = unchecked((ulong)info.BaseAddress.ToInt64());
            ulong size = info.RegionSize.ToUInt64();
            if (size == 0) break;
            if (info.State == MemCommit && IsReadable(info.Protect))
            {
                var region = new MemoryRegion(baseAddress, size, info.Protect, info.Type);
                _knownRegions.Add(region);
                _regions.Items.Add(region);
            }
            ulong next = baseAddress + size;
            if (next <= address) break;
            address = next;
        }
        _status.Text = $"{_knownRegions.Count:N0} regiões legíveis encontradas no PID {_selectedPid}.";
        _scanStatus.Text = $"Regiões carregadas: {_knownRegions.Count:N0}. Escolha o escopo e faça a primeira varredura.";
    }

    private async Task RunScanAsync(bool nextScan)
    {
        if (_processHandle == IntPtr.Zero || _scanInProgress)
        {
            _scanStatus.Text = "Selecione um processo válido primeiro.";
            return;
        }

        if (_knownRegions.Count == 0) ScanRegions();
        if (_knownRegions.Count == 0)
        {
            _scanStatus.Text = "Nenhuma região legível disponível.";
            return;
        }

        int typeIndex = _dataType.SelectedIndex;
        int mode = nextScan ? _nextScanMode.SelectedIndex : _firstScanMode.SelectedIndex;
        byte[]? firstBytes = null;
        byte[]? secondBytes = null;
        decimal firstValue = 0;
        decimal secondValue = 0;

        if (!nextScan)
        {
            if (mode != 4)
            {
                if (!TryGetSearchBytes(_scanValue.Text.Trim(), typeIndex,
                    out firstBytes, out firstValue, out string error))
                {
                    _scanStatus.Text = error;
                    return;
                }

                if (mode == 3)
                {
                    if (!TryGetSearchBytes(_scanValueTo.Text.Trim(), typeIndex,
                        out secondBytes, out secondValue, out error))
                    {
                        _scanStatus.Text = "Segundo valor inválido: " + error;
                        return;
                    }
                    if (firstValue > secondValue)
                    {
                        _scanStatus.Text = "No intervalo, o primeiro valor precisa ser menor ou igual ao segundo.";
                        return;
                    }
                }
            }
        }
        else
        {
            if (_candidates.Count == 0)
            {
                _scanStatus.Text = "Não há resultados anteriores. Faça a primeira varredura.";
                return;
            }

            if (mode == 0 || mode == 1 || mode == 2 || mode == 7 || mode == 8 || mode == 9)
            {
                if (!TryGetSearchBytes(_nextScanValue.Text.Trim(), typeIndex,
                    out firstBytes, out firstValue, out string error))
                {
                    _scanStatus.Text = error;
                    return;
                }

                if (mode == 9)
                {
                    if (!TryGetSearchBytes(_nextScanValueTo.Text.Trim(), typeIndex,
                        out secondBytes, out secondValue, out error))
                    {
                        _scanStatus.Text = "Segundo valor inválido: " + error;
                        return;
                    }
                    if (firstValue > secondValue)
                    {
                        _scanStatus.Text = "No intervalo, o primeiro valor precisa ser menor ou igual ao segundo.";
                        return;
                    }
                }
            }
        }

        List<MemoryRegion> regions = new();
        if (!nextScan)
        {
            if (_scanScope.SelectedIndex == 1)
            {
                if (_regions.SelectedItem is not MemoryRegion selected)
                {
                    _scanStatus.Text = "Na guia Regiões do processo, selecione uma região primeiro.";
                    return;
                }
                regions.Add(selected);
            }
            else
            {
                regions.AddRange(_knownRegions);
            }
        }

        _scanInProgress = true;
        SetScanControls(false);
        _scanStatus.Text = nextScan
            ? "Comparando os valores atuais com a fotografia da varredura anterior..."
            : mode == 4 ? "Registrando uma fotografia inicial dos valores..." : "Pesquisando memória legível...";

        try
        {
            IntPtr handle = _processHandle;
            List<ScanCandidate> priorCandidates = nextScan
                ? new List<ScanCandidate>(_candidates)
                : new List<ScanCandidate>();

            ScanBatch batch = await Task.Run(() => nextScan
                ? RefineCandidates(handle, priorCandidates, typeIndex, mode,
                    firstBytes, firstValue, secondValue)
                : FirstScan(handle, regions, typeIndex, mode,
                    firstBytes, firstValue, secondValue));

            _candidates.Clear();
            _candidates.AddRange(batch.Candidates);

            _results.BeginUpdate();
            _results.Items.Clear();
            foreach (ScanResult result in batch.Results)
                _results.Items.Add(result);
            _results.EndUpdate();

            _scanStatus.Text = $"{_candidates.Count:N0} resultado(s) • {batch.BytesRead / (1024.0 * 1024.0):N1} MB lidos.";
            if (batch.ResultLimitReached)
                _scanStatus.Text += " Limite de 100.000 resultados atingido.";
            if (batch.ReadLimitReached)
                _scanStatus.Text += " Limite de leitura de 512 MB atingido.";
            if (_candidates.Count == 0)
                _scanStatus.Text += " Nenhum endereço permaneceu; use Nova varredura para recomeçar.";
        }
        catch (Exception ex)
        {
            _scanStatus.Text = "Falha na varredura: " + ex.Message;
        }
        finally
        {
            _scanInProgress = false;
            SetScanControls(true);
        }
    }

    private ScanBatch FirstScan(
        IntPtr handle,
        List<MemoryRegion> regions,
        int typeIndex,
        int mode,
        byte[]? targetBytes,
        decimal targetValue,
        decimal upperValue)
    {
        var candidates = new List<ScanCandidate>();
        var results = new List<ScanResult>();
        int width = GetDataWidth(typeIndex);
        ulong totalRead = 0;
        const ulong maxBytesToRead = 512UL * 1024 * 1024;
        bool resultLimitReached = false;
        bool readLimitReached = false;

        foreach (MemoryRegion region in regions)
        {
            ulong offset = 0;
            byte[] carry = Array.Empty<byte>();

            while (offset < region.Size && candidates.Count < MaxResults && totalRead < maxBytesToRead)
            {
                int count = (int)Math.Min((ulong)ChunkSize,
                    Math.Min(region.Size - offset, maxBytesToRead - totalRead));
                if (count <= 0) break;

                var buffer = new byte[count];
                bool ok = ReadProcessMemory(handle,
                    new IntPtr(unchecked((long)(region.Base + offset))),
                    buffer, (UIntPtr)count, out UIntPtr bytesRead);
                int actual = (int)Math.Min((ulong)count, bytesRead.ToUInt64());

                if (actual > 0)
                {
                    var combined = new byte[carry.Length + actual];
                    if (carry.Length > 0)
                        Buffer.BlockCopy(carry, 0, combined, 0, carry.Length);
                    Buffer.BlockCopy(buffer, 0, combined, carry.Length, actual);

                    ulong combinedAddress = region.Base + offset - (ulong)carry.Length;
                    for (int i = 0; i <= combined.Length - width && candidates.Count < MaxResults; i++)
                    {
                        if (!MatchesFirstScan(combined, i, typeIndex, mode,
                            targetBytes, targetValue, upperValue))
                            continue;

                        var snapshot = new byte[width];
                        Buffer.BlockCopy(combined, i, snapshot, 0, width);
                        ulong foundAddress = combinedAddress + (ulong)i;
                        candidates.Add(new ScanCandidate(foundAddress, snapshot));
                        results.Add(new ScanResult(foundAddress, FormatValue(snapshot, 0, typeIndex)));
                    }

                    totalRead += (ulong)actual;
                    int carryLength = ok && actual == count ? Math.Min(width - 1, combined.Length) : 0;
                    carry = new byte[carryLength];
                    if (carryLength > 0)
                        Buffer.BlockCopy(combined, combined.Length - carryLength, carry, 0, carryLength);
                }
                else
                {
                    carry = Array.Empty<byte>();
                }

                offset += (ulong)count;
            }

            if (candidates.Count >= MaxResults)
            {
                resultLimitReached = true;
                break;
            }
            if (totalRead >= maxBytesToRead)
            {
                readLimitReached = true;
                break;
            }
        }

        return new ScanBatch(candidates, results, totalRead,
            resultLimitReached, readLimitReached);
    }

    private ScanBatch RefineCandidates(
        IntPtr handle,
        List<ScanCandidate> previous,
        int typeIndex,
        int mode,
        byte[]? targetBytes,
        decimal targetValue,
        decimal upperValue)
    {
        var candidates = new List<ScanCandidate>();
        var results = new List<ScanResult>();
        ulong totalRead = 0;
        int width = GetDataWidth(typeIndex);

        foreach (ScanCandidate candidate in previous)
        {
            var current = new byte[width];
            bool ok = ReadProcessMemory(handle,
                new IntPtr(unchecked((long)candidate.Address)),
                current, (UIntPtr)width, out UIntPtr bytesRead);

            if (!ok || bytesRead.ToUInt64() != (ulong)width)
                continue;

            totalRead += (ulong)width;
            if (!MatchesNextScan(current, candidate.PreviousValue, typeIndex,
                mode, targetBytes, targetValue, upperValue))
                continue;

            var snapshot = new byte[width];
            Buffer.BlockCopy(current, 0, snapshot, 0, width);
            candidates.Add(new ScanCandidate(candidate.Address, snapshot));
            results.Add(new ScanResult(candidate.Address, FormatValue(current, 0, typeIndex)));
        }

        return new ScanBatch(candidates, results, totalRead, false, false);
    }

    private static bool MatchesFirstScan(
        byte[] data, int offset, int typeIndex, int mode,
        byte[]? targetBytes, decimal targetValue, decimal upperValue)
    {
        if (mode == 4) return true;

        if (mode == 0)
            return targetBytes is not null && Matches(data, offset, targetBytes);

        if (!TryReadNumeric(data, offset, typeIndex, out decimal current))
            return false;

        return mode switch
        {
            1 => current > targetValue,
            2 => current < targetValue,
            3 => current >= targetValue && current <= upperValue,
            _ => false
        };
    }

    private static bool MatchesNextScan(
        byte[] current, byte[] previous, int typeIndex, int mode,
        byte[]? targetBytes, decimal targetValue, decimal upperValue)
    {
        if (mode == 5) return !Matches(current, 0, previous);
        if (mode == 6) return Matches(current, 0, previous);

        if (!TryReadNumeric(current, 0, typeIndex, out decimal currentValue))
            return false;

        if (mode == 0)
            return currentValue == targetValue;
        if (mode == 1)
            return currentValue > targetValue;
        if (mode == 2)
            return currentValue < targetValue;
        if (mode == 9)
            return currentValue >= targetValue && currentValue <= upperValue;

        if (!TryReadNumeric(previous, 0, typeIndex, out decimal previousValue))
            return false;

        return mode switch
        {
            3 => currentValue > previousValue,
            4 => currentValue < previousValue,
            7 => currentValue - previousValue == targetValue,
            8 => previousValue - currentValue == targetValue,
            _ => false
        };
    }

    private static bool Matches(byte[] source, int offset, byte[] target)
    {
        if (offset < 0 || offset + target.Length > source.Length) return false;
        for (int i = 0; i < target.Length; i++)
            if (source[offset + i] != target[i]) return false;
        return true;
    }

    private static int GetDataWidth(int typeIndex) => typeIndex switch
    {
        0 or 6 => 1,
        1 or 7 => 2,
        2 or 8 => 4,
        3 or 9 or 5 => 8,
        4 => 4,
        _ => 4
    };

    private static bool TryReadNumeric(byte[] data, int offset, int typeIndex, out decimal value)
    {
        value = 0;
        try
        {
            switch (typeIndex)
            {
                case 0: value = data[offset]; return true;
                case 1: value = BitConverter.ToUInt16(data, offset); return true;
                case 2: value = BitConverter.ToUInt32(data, offset); return true;
                case 3: value = BitConverter.ToUInt64(data, offset); return true;
                case 4:
                    float single = BitConverter.ToSingle(data, offset);
                    return float.IsFinite(single) && decimal.TryParse(
                        single.ToString("R", CultureInfo.InvariantCulture),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out value);
                case 5:
                    double dbl = BitConverter.ToDouble(data, offset);
                    return double.IsFinite(dbl) && decimal.TryParse(
                        dbl.ToString("R", CultureInfo.InvariantCulture),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out value);
                case 6: value = unchecked((sbyte)data[offset]); return true;
                case 7: value = BitConverter.ToInt16(data, offset); return true;
                case 8: value = BitConverter.ToInt32(data, offset); return true;
                case 9: value = BitConverter.ToInt64(data, offset); return true;
                default: return false;
            }
        }
        catch (Exception ex) when (ex is ArgumentException || ex is OverflowException)
        {
            return false;
        }
    }

    private static string FormatValue(byte[] data, int offset, int typeIndex) => typeIndex switch
    {
        0 => data[offset].ToString(CultureInfo.InvariantCulture),
        1 => BitConverter.ToUInt16(data, offset).ToString(CultureInfo.InvariantCulture),
        2 => BitConverter.ToUInt32(data, offset).ToString(CultureInfo.InvariantCulture),
        3 => BitConverter.ToUInt64(data, offset).ToString(CultureInfo.InvariantCulture),
        4 => BitConverter.ToSingle(data, offset).ToString("G", CultureInfo.InvariantCulture),
        5 => BitConverter.ToDouble(data, offset).ToString("G", CultureInfo.InvariantCulture),
        6 => unchecked((sbyte)data[offset]).ToString(CultureInfo.InvariantCulture),
        7 => BitConverter.ToInt16(data, offset).ToString(CultureInfo.InvariantCulture),
        8 => BitConverter.ToInt32(data, offset).ToString(CultureInfo.InvariantCulture),
        9 => BitConverter.ToInt64(data, offset).ToString(CultureInfo.InvariantCulture),
        _ => "?"
    };

    private static bool TryGetSearchBytes(
        string value, int typeIndex, out byte[] bytes, out decimal numericValue, out string error)
    {
        bytes = Array.Empty<byte>();
        numericValue = 0;
        error = "Valor inválido para o tipo selecionado. Use ponto como separador decimal.";
        try
        {
            switch (typeIndex)
            {
                case 0:
                    if (byte.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte b))
                    { bytes = new[] { b }; numericValue = b; return true; }
                    break;
                case 1:
                    if (ushort.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort us))
                    { bytes = BitConverter.GetBytes(us); numericValue = us; return true; }
                    break;
                case 2:
                    if (uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint ui))
                    { bytes = BitConverter.GetBytes(ui); numericValue = ui; return true; }
                    break;
                case 3:
                    if (ulong.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong ul))
                    { bytes = BitConverter.GetBytes(ul); numericValue = ul; return true; }
                    break;
                case 4:
                    if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && float.IsFinite(f)
                        && decimal.TryParse(f.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float,
                            CultureInfo.InvariantCulture, out numericValue))
                    { bytes = BitConverter.GetBytes(f); return true; }
                    break;
                case 5:
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d)
                        && decimal.TryParse(d.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float,
                            CultureInfo.InvariantCulture, out numericValue))
                    { bytes = BitConverter.GetBytes(d); return true; }
                    break;
                case 6:
                    if (sbyte.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out sbyte sb))
                    { bytes = new[] { unchecked((byte)sb) }; numericValue = sb; return true; }
                    break;
                case 7:
                    if (short.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out short ss))
                    { bytes = BitConverter.GetBytes(ss); numericValue = ss; return true; }
                    break;
                case 8:
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int si))
                    { bytes = BitConverter.GetBytes(si); numericValue = si; return true; }
                    break;
                case 9:
                    if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long sl))
                    { bytes = BitConverter.GetBytes(sl); numericValue = sl; return true; }
                    break;
            }
        }
        catch (Exception ex) when (ex is ArgumentException || ex is OverflowException) { }
        return false;
    }

    private void UpdateScanInputState()
    {
        int firstMode = _firstScanMode.SelectedIndex;
        _scanValue.Enabled = firstMode != 4 && firstMode >= 0;
        _scanValueTo.Enabled = firstMode == 3;

        int nextMode = _nextScanMode.SelectedIndex;
        bool needsSingleValue = nextMode == 0 || nextMode == 1 || nextMode == 2
            || nextMode == 7 || nextMode == 8;
        _nextScanValue.Enabled = needsSingleValue || nextMode == 9;
        _nextScanValueTo.Enabled = nextMode == 9;
    }

    private void SetScanControls(bool enabled)
    {
        _processes.Enabled = enabled;
        _dataType.Enabled = enabled;
        _scanScope.Enabled = enabled;
        _firstScanMode.Enabled = enabled;
        _nextScanMode.Enabled = enabled;
        _scanValue.Enabled = enabled && _firstScanMode.SelectedIndex != 4;
        _scanValueTo.Enabled = enabled && _firstScanMode.SelectedIndex == 3;
        _nextScanValue.Enabled = enabled && (_nextScanMode.SelectedIndex == 0
            || _nextScanMode.SelectedIndex == 1 || _nextScanMode.SelectedIndex == 2
            || _nextScanMode.SelectedIndex == 7 || _nextScanMode.SelectedIndex == 8
            || _nextScanMode.SelectedIndex == 9);
        _nextScanValueTo.Enabled = enabled && _nextScanMode.SelectedIndex == 9;
        UpdateScanActionStates();
    }

    private void ResetScan()
    {
        _candidates.Clear();
        _results.Items.Clear();
        _scanStatus.Text = "Varredura limpa. Escolha o tipo e o modo da primeira varredura.";
        UpdateScanActionStates();
    }

    private uint GetRequestedProcessAccess()
    {
        uint access = ProcessVmRead | ProcessQueryInformation;
        if (_allowMemoryEdits.Checked)
            access |= ProcessVmWrite | ProcessVmOperation;
        return access;
    }

    private void ToggleMemoryEditMode()
    {
        if (_updatingEditToggle)
            return;

        if (_selectedPid <= 0)
        {
            SetEditToggle(false);
            return;
        }

        if (_allowMemoryEdits.Checked)
        {
            DialogResult consent = MessageBox.Show(
                this,
                "A edição grava bytes diretamente no processo do SM64CoopDX. Um valor incorreto pode travar o jogo ou corromper o estado atual. Use apenas em testes locais/offline; não use para interferir em partidas multiplayer. Cada gravação também pedirá confirmação.\n\nDeseja habilitar a edição?",
                "Habilitar edição de memória",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (consent != DialogResult.Yes)
            {
                SetEditToggle(false);
                return;
            }
        }

        ReopenProcessHandle();
    }

    private void SetEditToggle(bool value)
    {
        _updatingEditToggle = true;
        _allowMemoryEdits.Checked = value;
        _updatingEditToggle = false;
    }

    private void ReopenProcessHandle()
    {
        if (_selectedPid <= 0)
            return;

        CloseProcessHandle();
        _processHandle = OpenProcess(GetRequestedProcessAccess(), false, _selectedPid);

        if (_processHandle == IntPtr.Zero && _allowMemoryEdits.Checked)
        {
            int error = Marshal.GetLastWin32Error();
            SetEditToggle(false);
            _processHandle = OpenProcess(ProcessVmRead | ProcessQueryInformation, false, _selectedPid);
            _status.Text = $"O Windows recusou acesso de escrita (erro {error}). O inspetor voltou ao modo de leitura.";
        }
        else if (_processHandle == IntPtr.Zero)
        {
            _status.Text = $"Não foi possível reabrir o processo. Erro Win32: {Marshal.GetLastWin32Error()}.";
        }
        else
        {
            _status.Text = _allowMemoryEdits.Checked
                ? "Edição habilitada. Duplo clique em um byte hexadecimal ou use Editar selecionado."
                : "Edição desabilitada. O processo voltou ao modo somente leitura.";
        }

        _allowMemoryEdits.Enabled = _processHandle != IntPtr.Zero;
        UpdateMemoryModeUi();
    }

    private void TryEditByteAtPosition(Point location)
    {
        TryEditByteAtCharIndex(_memoryText.GetCharIndexFromPosition(location));
    }

    private void TryEditSelectedMemoryByte()
    {
        TryEditByteAtCharIndex(_memoryText.SelectionStart);
    }

    private void TryEditByteAtCharIndex(int charIndex)
    {
        if (!_allowMemoryEdits.Checked || _processHandle == IntPtr.Zero)
        {
            _status.Text = "Ative Permitir edição antes de alterar bytes.";
            return;
        }

        int lineNumber = _memoryText.GetLineFromCharIndex(charIndex);
        int lineStart = _memoryText.GetFirstCharIndexFromLine(lineNumber);
        if (lineStart < 0)
            return;

        string[] lines = _memoryText.Lines;
        if (lineNumber < 0 || lineNumber >= lines.Length)
            return;

        string line = lines[lineNumber];
        if (line.Length < 18 ||
            !ulong.TryParse(line.Substring(0, 16), NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out ulong lineAddress))
            return;

        int relative = charIndex - lineStart;
        for (int byteIndex = 0; byteIndex < 16; byteIndex++)
        {
            int byteStart = 18 + byteIndex * 3 + (byteIndex >= 8 ? 1 : 0);
            if (relative < byteStart || relative > byteStart + 1)
                continue;

            string[] parts = line.Split('|');
            if (parts.Length < 2)
                return;
            string hexPart = parts[0];
            int available = Math.Min(16, Math.Max(0, (hexPart.Length - 18 - (byteIndex >= 8 ? 1 : 0) + 2) / 3));
            if (byteIndex >= available)
                return;

            string rawByte = line.Substring(byteStart, 2);
            if (!byte.TryParse(rawByte, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte current))
                return;

            EditMemoryValue(lineAddress + (ulong)byteIndex, 0, current.ToString(CultureInfo.InvariantCulture));
            return;
        }
    }

    private string? EditMemoryValue(ulong address, int typeIndex, string currentValue)
    {
        if (!_allowMemoryEdits.Checked || _processHandle == IntPtr.Zero)
        {
            _status.Text = "A edição está desativada. Marque Permitir edição primeiro.";
            return null;
        }

        if (typeIndex < 0 || typeIndex > 9)
        {
            _status.Text = "Tipo de valor inválido.";
            return null;
        }

        string typeName = _dataType.Items[typeIndex]?.ToString() ?? "Byte";
        using var editor = new Form
        {
            Text = "Editar memória",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(440, 158),
            BackColor = Color.FromArgb(15, 24, 18),
            ForeColor = Color.FromArgb(220, 239, 225),
            Font = new Font("Segoe UI", 9F)
        };

        var addressLabel = new Label
        {
            Text = $"Endereço: 0x{address:X16}    Tipo: {typeName}",
            AutoSize = true,
            Location = new Point(14, 14),
            ForeColor = Color.FromArgb(190, 216, 198)
        };
        editor.Controls.Add(addressLabel);

        var valueLabel = new Label
        {
            Text = "Novo valor:",
            AutoSize = true,
            Location = new Point(14, 49),
            ForeColor = Color.FromArgb(190, 216, 198)
        };
        editor.Controls.Add(valueLabel);

        var valueBox = new TextBox
        {
            Location = new Point(102, 45),
            Width = 320,
            Text = currentValue
        };
        StyleControl(valueBox);
        editor.Controls.Add(valueBox);

        var save = StyledButton("Gravar", 105);
        save.Location = new Point(205, 96);
        save.Click += (_, _) => editor.DialogResult = DialogResult.OK;
        editor.Controls.Add(save);

        var cancel = StyledButton("Cancelar", 105);
        cancel.Location = new Point(317, 96);
        cancel.Click += (_, _) => editor.DialogResult = DialogResult.Cancel;
        editor.Controls.Add(cancel);

        editor.AcceptButton = save;
        editor.CancelButton = cancel;
        valueBox.SelectAll();

        if (editor.ShowDialog(this) != DialogResult.OK)
            return null;

        string newValue = valueBox.Text.Trim();
        if (!TryGetSearchBytes(newValue, typeIndex, out byte[] bytes,
            out _, out string parseError))
        {
            _status.Text = parseError;
            MessageBox.Show(this, parseError, "Valor inválido", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }

        DialogResult confirmation = MessageBox.Show(
            this,
            $"Gravar {BitConverter.ToString(bytes)} em 0x{address:X16}?\n\nIsso altera a memória do jogo em execução. O jogo pode fechar ou ficar instável.",
            "Confirmar gravação",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (confirmation != DialogResult.Yes)
            return null;

        if (!TryWriteMemory(address, bytes))
            return null;

        UpdateScanSnapshots(address, bytes);
        _status.Text = $"Gravados {bytes.Length} byte(s) em 0x{address:X16}.";
        if (_tabs.SelectedIndex == 1)
            ReadMemoryAtAddress();
        return newValue;
    }

    private bool TryWriteMemory(ulong address, byte[] bytes)
    {
        if (!_allowMemoryEdits.Checked || _processHandle == IntPtr.Zero)
        {
            _status.Text = "O processo não está aberto com permissão de escrita.";
            return false;
        }

        bool ok = WriteProcessMemory(
            _processHandle,
            new IntPtr(unchecked((long)address)),
            bytes,
            (UIntPtr)bytes.Length,
            out UIntPtr written);

        if (!ok || written.ToUInt64() != (ulong)bytes.Length)
        {
            _status.Text = $"Falha ao gravar a memória. Gravados {written.ToUInt64()} de {bytes.Length} byte(s). Erro Win32: {Marshal.GetLastWin32Error()}.";
            return false;
        }

        return true;
    }

    private void UpdateScanSnapshots(ulong address, byte[] writtenBytes)
    {
        ulong writeEnd = address + (ulong)writtenBytes.Length;
        for (int i = 0; i < _candidates.Count; i++)
        {
            ScanCandidate candidate = _candidates[i];
            ulong candidateEnd = candidate.Address + (ulong)candidate.PreviousValue.Length;
            ulong overlapStart = Math.Max(address, candidate.Address);
            ulong overlapEnd = Math.Min(writeEnd, candidateEnd);
            if (overlapStart >= overlapEnd)
                continue;

            byte[] snapshot = (byte[])candidate.PreviousValue.Clone();
            int sourceOffset = (int)(overlapStart - address);
            int targetOffset = (int)(overlapStart - candidate.Address);
            int count = (int)(overlapEnd - overlapStart);
            Buffer.BlockCopy(writtenBytes, sourceOffset, snapshot, targetOffset, count);
            _candidates[i] = new ScanCandidate(candidate.Address, snapshot);

            if (i < _results.Items.Count)
                _results.Items[i] = new ScanResult(candidate.Address, FormatValue(snapshot, 0, _dataType.SelectedIndex));
        }
    }

    private void ReadMemoryAtAddress()
    {
        if (_processHandle == IntPtr.Zero)
        {
            _status.Text = "Selecione um processo válido primeiro.";
            return;
        }
        string raw = _address.Text.Trim().Replace("0x", "", StringComparison.OrdinalIgnoreCase);
        if (!ulong.TryParse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong address))
        {
            _status.Text = "Endereço inválido. Use hexadecimal, por exemplo 0x7FF600001000.";
            return;
        }
        int requested = (int)_length.Value;
        var buffer = new byte[requested];
        bool ok = ReadProcessMemory(_processHandle, new IntPtr(unchecked((long)address)),
            buffer, (UIntPtr)requested, out UIntPtr bytesRead);
        int actual = (int)bytesRead.ToUInt64();
        if (!ok && actual == 0)
        {
            _status.Text = $"Falha na leitura. Erro Win32: {Marshal.GetLastWin32Error()}.";
            _memoryText.Clear();
            return;
        }
        var output = new StringBuilder();
        for (int offset = 0; offset < actual; offset += 16)
        {
            int lineLength = Math.Min(16, actual - offset);
            output.Append((address + (ulong)offset).ToString("X16")).Append("  ");
            for (int i = 0; i < 16; i++)
            {
                if (i < lineLength) output.Append(buffer[offset + i].ToString("X2")).Append(' ');
                else output.Append("   ");
                if (i == 7) output.Append(' ');
            }
            output.Append(" |");
            for (int i = 0; i < lineLength; i++)
            {
                byte value = buffer[offset + i];
                output.Append(value >= 32 && value <= 126 ? (char)value : '.');
            }
            output.AppendLine("|");
        }
        _memoryText.Text = output.ToString();
        ApplyMemoryDumpColors();
        _status.Text = $"Lidos {actual} de {requested} bytes em 0x{address:X}.";
    }

    private void ApplyMemoryDumpColors()
    {
        int oldSelectionStart = _memoryText.SelectionStart;
        int oldSelectionLength = _memoryText.SelectionLength;
        string[] lines = _memoryText.Lines;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            int lineStart = _memoryText.GetFirstCharIndexFromLine(i);
            if (lineStart < 0 || line.Length == 0)
                continue;

            int addressLength = Math.Min(16, line.Length);
            _memoryText.Select(lineStart, addressLength);
            _memoryText.SelectionColor = Color.FromArgb(126, 165, 205);

            int firstSeparator = line.IndexOf('|');
            int lastSeparator = line.LastIndexOf('|');
            if (firstSeparator >= 18)
            {
                _memoryText.Select(lineStart + 18, firstSeparator - 18);
                _memoryText.SelectionColor = Color.FromArgb(133, 222, 157);
            }

            if (lastSeparator > firstSeparator && firstSeparator >= 0)
            {
                _memoryText.Select(lineStart + firstSeparator + 1,
                    lastSeparator - firstSeparator - 1);
                _memoryText.SelectionColor = Color.FromArgb(191, 201, 174);
            }
        }

        int safeStart = Math.Min(oldSelectionStart, _memoryText.TextLength);
        int safeLength = Math.Min(oldSelectionLength,
            Math.Max(0, _memoryText.TextLength - safeStart));
        _memoryText.Select(safeStart, safeLength);
    }

    private void CloseProcessHandle()
    {
        if (_processHandle != IntPtr.Zero)
        {
            CloseHandle(_processHandle);
            _processHandle = IntPtr.Zero;
        }
    }

    private static bool IsReadable(uint protection)
    {
        if ((protection & (PageGuard | PageNoAccess)) != 0) return false;
        uint basic = protection & 0xFF;
        return basic == PageReadOnly || basic == PageReadWrite || basic == PageWriteCopy
            || basic == PageExecuteRead || basic == PageExecuteReadWrite || basic == PageExecuteWriteCopy;
    }

    private static string ProtectionName(uint protection) => (protection & 0xFF) switch
    {
        PageReadOnly => "R", PageReadWrite => "RW", PageWriteCopy => "WC",
        PageExecuteRead => "RX", PageExecuteReadWrite => "RWX",
        PageExecuteWriteCopy => "WCX", _ => "?"
    };

    private static string TypeName(uint type) => type switch
    {
        0x20000 => "Private", 0x40000 => "Mapped", 0x1000000 => "Image", _ => "Other"
    };
}