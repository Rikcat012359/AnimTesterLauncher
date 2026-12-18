using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Drawing;

namespace AnimTesterLauncher;

internal sealed class MemoryInspectorForm : Form
{
    private const uint ProcessVmRead = 0x0010;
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

    private readonly ComboBox _processes = new();
    private readonly TabControl _tabs = new();
    private readonly ListBox _regions = new();
    private readonly TextBox _address = new();
    private readonly NumericUpDown _length = new();
    private readonly TextBox _memoryText = new();
    private readonly Label _status = new();
    private readonly ComboBox _dataType = new();
    private readonly ComboBox _scanScope = new();
    private readonly TextBox _scanValue = new();
    private readonly ListBox _results = new();
    private readonly Label _scanStatus = new();
    private readonly Button _firstScan = new();
    private readonly Button _nextScan = new();
    private readonly Button _newScan = new();
    private readonly List<MemoryRegion> _knownRegions = new();
    private readonly List<ulong> _candidateAddresses = new();
    private IntPtr _processHandle = IntPtr.Zero;
    private int _selectedPid;
    private bool _scanInProgress;

    public MemoryInspectorForm()
    {
        Text = "AnimTester — Explorador de memória";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(980, 680);
        Size = new Size(1220, 820);
        BackColor = Color.FromArgb(10, 15, 12);
        ForeColor = Color.FromArgb(220, 239, 225);
        Font = new Font("Segoe UI", 9F);
        BuildUi();
        RefreshProcesses();
        FormClosed += (_, _) => CloseProcessHandle();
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
            Text = "Varredura e inspeção de dados do processo • somente leitura",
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
        var refresh = StyledButton("Atualizar", 95);
        refresh.Click += (_, _) => RefreshProcesses();
        processBar.Controls.Add(refresh);
        root.Controls.Add(processBar, 0, 1);

        _tabs.Dock = DockStyle.Fill;
        _tabs.Controls.Add(BuildScanTab());
        _tabs.Controls.Add(BuildMemoryTab());
        _tabs.Controls.Add(BuildRegionsTab());
        root.Controls.Add(_tabs, 0, 2);
        Controls.Add(root);
    }

    private TabPage BuildScanTab()
    {
        var page = NewTab("Varredura de valores");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            Padding = new Padding(10), BackColor = page.BackColor
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

        var options = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = true, BackColor = page.BackColor,
            Padding = new Padding(0, 4, 0, 0)
        };
        options.Controls.Add(StyledLabel("Tipo:"));
        _dataType.DropDownStyle = ComboBoxStyle.DropDownList;
        _dataType.Items.AddRange(new object[] { "Byte (1)", "2 Bytes", "4 Bytes", "Float", "Double" });
        _dataType.SelectedIndex = 2;
        _dataType.Width = 110;
        StyleControl(_dataType);
        options.Controls.Add(_dataType);

        options.Controls.Add(StyledLabel("Escopo:"));
        _scanScope.DropDownStyle = ComboBoxStyle.DropDownList;
        _scanScope.Items.AddRange(new object[] { "Todas as regiões legíveis", "Região selecionada na guia Regiões" });
        _scanScope.SelectedIndex = 0;
        _scanScope.Width = 260;
        StyleControl(_scanScope);
        options.Controls.Add(_scanScope);

        options.Controls.Add(StyledLabel("Valor exato:"));
        _scanValue.Width = 130;
        _scanValue.Text = "0";
        StyleControl(_scanValue);
        options.Controls.Add(_scanValue);

        _firstScan.Text = "Primeira varredura";
        StyleButton(_firstScan, 140);
        _firstScan.Click += async (_, _) => await RunScanAsync(false);
        options.Controls.Add(_firstScan);

        _nextScan.Text = "Próxima varredura";
        StyleButton(_nextScan, 140);
        _nextScan.Enabled = false;
        _nextScan.Click += async (_, _) => await RunScanAsync(true);
        options.Controls.Add(_nextScan);

        _newScan.Text = "Nova varredura";
        StyleButton(_newScan, 120);
        _newScan.Click += (_, _) => ResetScan();
        options.Controls.Add(_newScan);
        layout.Controls.Add(options, 0, 0);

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
                _address.Text = "0x" + result.Address.ToString("X");
                _tabs.SelectedIndex = 1;
                ReadMemoryAtAddress();
            }
        };
        layout.Controls.Add(_results, 0, 1);

        _scanStatus.Dock = DockStyle.Fill;
        _scanStatus.TextAlign = ContentAlignment.MiddleLeft;
        _scanStatus.ForeColor = Color.FromArgb(151, 177, 158);
        _scanStatus.Text = "Selecione o processo. Faça a primeira varredura e refine os resultados com Próxima varredura.";
        layout.Controls.Add(_scanStatus, 0, 2);
        page.Controls.Add(layout);
        return page;
    }

    private TabPage BuildMemoryTab()
    {
        var page = NewTab("Visualizador de memória");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            Padding = new Padding(10), BackColor = page.BackColor
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false, BackColor = page.BackColor,
            Padding = new Padding(0, 4, 0, 0)
        };
        bar.Controls.Add(StyledLabel("Endereço:"));
        _address.Width = 210;
        _address.Text = "0x0";
        StyleControl(_address);
        bar.Controls.Add(_address);
        bar.Controls.Add(StyledLabel("Bytes:"));
        _length.Minimum = 16;
        _length.Maximum = 512;
        _length.Increment = 16;
        _length.Value = 128;
        _length.Width = 65;
        StyleControl(_length);
        bar.Controls.Add(_length);
        var read = StyledButton("Ler memória", 110);
        read.Click += (_, _) => ReadMemoryAtAddress();
        bar.Controls.Add(read);
        layout.Controls.Add(bar, 0, 0);

        _memoryText.Dock = DockStyle.Fill;
        _memoryText.Multiline = true;
        _memoryText.ReadOnly = true;
        _memoryText.WordWrap = false;
        _memoryText.ScrollBars = ScrollBars.Both;
        _memoryText.BackColor = Color.FromArgb(7, 12, 9);
        _memoryText.ForeColor = Color.FromArgb(143, 232, 164);
        _memoryText.BorderStyle = BorderStyle.FixedSingle;
        _memoryText.Font = new Font("Consolas", 10F);
        layout.Controls.Add(_memoryText, 0, 1);

        _status.Dock = DockStyle.Fill;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.ForeColor = Color.FromArgb(151, 177, 158);
        _status.Text = "Escolha um endereço ou dê duplo clique em um resultado da varredura.";
        layout.Controls.Add(_status, 0, 2);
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
            CloseProcessHandle();
            _selectedPid = 0;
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
        CloseProcessHandle();
        _selectedPid = item.Id;
        _processHandle = OpenProcess(ProcessVmRead | ProcessQueryInformation, false, item.Id);
        _regions.Items.Clear();
        _knownRegions.Clear();
        _memoryText.Clear();
        ResetScan();
        _status.Text = _processHandle == IntPtr.Zero
            ? $"Não foi possível abrir PID {item.Id} para leitura. Erro Win32: {Marshal.GetLastWin32Error()}."
            : $"Conectado ao PID {item.Id}. Atualize as regiões para começar.";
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
        if (!TryGetSearchBytes(_scanValue.Text.Trim(), _dataType.SelectedIndex, out byte[] target, out string error))
        {
            _scanStatus.Text = error;
            return;
        }
        if (nextScan && _candidateAddresses.Count == 0)
        {
            _scanStatus.Text = "Não há resultados anteriores. Faça uma primeira varredura.";
            return;
        }

        List<MemoryRegion> regions;
        if (_scanScope.SelectedIndex == 1)
        {
            if (_regions.SelectedItem is not MemoryRegion selected)
            {
                _scanStatus.Text = "Na guia Regiões do processo, selecione uma região primeiro.";
                return;
            }
            regions = new List<MemoryRegion> { selected };
        }
        else regions = new List<MemoryRegion>(_knownRegions);

        _scanInProgress = true;
        SetScanControls(false);
        _scanStatus.Text = nextScan ? "Refinando resultados..." : "Pesquisando memória legível...";
        try
        {
            IntPtr handle = _processHandle;
            int typeIndex = _dataType.SelectedIndex;
            List<ScanResult> found = await Task.Run(() =>
                nextScan
                    ? RefineCandidates(handle, _candidateAddresses, target, typeIndex)
                    : FirstScan(handle, regions, target, typeIndex));

            _candidateAddresses.Clear();
            foreach (ScanResult result in found) _candidateAddresses.Add(result.Address);
            _results.BeginUpdate();
            _results.Items.Clear();
            foreach (ScanResult result in found) _results.Items.Add(result);
            _results.EndUpdate();
            _nextScan.Enabled = _candidateAddresses.Count > 0;
            _scanStatus.Text = $"{_candidateAddresses.Count:N0} resultado(s). Duplo clique em um endereço para abrir no visualizador.";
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

    private List<ScanResult> FirstScan(IntPtr handle, List<MemoryRegion> regions, byte[] target, int typeIndex)
    {
        var found = new List<ScanResult>();
        ulong totalRead = 0;
        foreach (MemoryRegion region in regions)
        {
            ulong offset = 0;
            while (offset < region.Size && found.Count < MaxResults && totalRead < 512UL * 1024 * 1024)
            {
                int count = (int)Math.Min((ulong)ChunkSize, region.Size - offset);
                var buffer = new byte[count];
                bool ok = ReadProcessMemory(handle, new IntPtr(unchecked((long)(region.Base + offset))),
                    buffer, (UIntPtr)count, out UIntPtr bytesRead);
                int actual = (int)Math.Min((ulong)count, bytesRead.ToUInt64());
                if (ok || actual > 0)
                {
                    int width = target.Length;
                    for (int i = 0; i <= actual - width && found.Count < MaxResults; i++)
                    {
                        if (Matches(buffer, i, target))
                        {
                            ulong foundAddress = region.Base + offset + (ulong)i;
                            found.Add(new ScanResult(foundAddress, FormatValue(buffer, i, typeIndex)));
                        }
                    }
                    totalRead += (ulong)actual;
                }
                offset += (ulong)count;
            }
            if (found.Count >= MaxResults || totalRead >= 512UL * 1024 * 1024) break;
        }
        return found;
    }

    private List<ScanResult> RefineCandidates(IntPtr handle, List<ulong> candidates, byte[] target, int typeIndex)
    {
        var found = new List<ScanResult>();
        foreach (ulong address in candidates)
        {
            var buffer = new byte[target.Length];
            bool ok = ReadProcessMemory(handle, new IntPtr(unchecked((long)address)),
                buffer, (UIntPtr)buffer.Length, out UIntPtr bytesRead);
            if (ok && bytesRead.ToUInt64() == (ulong)buffer.Length && Matches(buffer, 0, target))
                found.Add(new ScanResult(address, FormatValue(buffer, 0, typeIndex)));
        }
        return found;
    }

    private static bool Matches(byte[] source, int offset, byte[] target)
    {
        for (int i = 0; i < target.Length; i++)
            if (source[offset + i] != target[i]) return false;
        return true;
    }

    private static string FormatValue(byte[] data, int offset, int typeIndex) => typeIndex switch
    {
        0 => data[offset].ToString(CultureInfo.InvariantCulture),
        1 => BitConverter.ToUInt16(data, offset).ToString(CultureInfo.InvariantCulture),
        2 => BitConverter.ToUInt32(data, offset).ToString(CultureInfo.InvariantCulture),
        3 => BitConverter.ToSingle(data, offset).ToString("G", CultureInfo.InvariantCulture),
        4 => BitConverter.ToDouble(data, offset).ToString("G", CultureInfo.InvariantCulture),
        _ => "?"
    };

    private static bool TryGetSearchBytes(string value, int typeIndex, out byte[] bytes, out string error)
    {
        bytes = Array.Empty<byte>();
        error = "Valor inválido para o tipo selecionado.";
        try
        {
            switch (typeIndex)
            {
                case 0:
                    if (byte.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte b))
                    { bytes = BitConverter.GetBytes(b); return true; }
                    break;
                case 1:
                    if (ushort.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort s))
                    { bytes = BitConverter.GetBytes(s); return true; }
                    break;
                case 2:
                    if (uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint i))
                    { bytes = BitConverter.GetBytes(i); return true; }
                    break;
                case 3:
                    if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float f))
                    { bytes = BitConverter.GetBytes(f); return true; }
                    break;
                case 4:
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                    { bytes = BitConverter.GetBytes(d); return true; }
                    break;
            }
        }
        catch { }
        return false;
    }

    private void SetScanControls(bool enabled)
    {
        _processes.Enabled = enabled;
        _dataType.Enabled = enabled;
        _scanScope.Enabled = enabled;
        _scanValue.Enabled = enabled;
        _firstScan.Enabled = enabled;
        _newScan.Enabled = enabled;
        _nextScan.Enabled = enabled && _candidateAddresses.Count > 0;
    }

    private void ResetScan()
    {
        _candidateAddresses.Clear();
        _results.Items.Clear();
        _nextScan.Enabled = false;
        _scanStatus.Text = "Varredura limpa. Configure o tipo e o valor e clique em Primeira varredura.";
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
        _status.Text = $"Lidos {actual} de {requested} bytes em 0x{address:X}.";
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