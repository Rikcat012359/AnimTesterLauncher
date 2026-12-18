using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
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

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern UIntPtr VirtualQueryEx(
        IntPtr process, IntPtr address, out MemoryBasicInformation information, UIntPtr length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(
        IntPtr process, IntPtr address, [Out] byte[] buffer, UIntPtr size, out UIntPtr bytesRead);

    private readonly ComboBox _processes = new();
    private readonly ListBox _regions = new();
    private readonly TextBox _address = new();
    private readonly NumericUpDown _length = new();
    private readonly TextBox _memoryText = new();
    private readonly Label _status = new();
    private IntPtr _processHandle = IntPtr.Zero;
    private int _selectedPid;

    public MemoryInspectorForm()
    {
        Text = "AnimTester — Inspetor de memória";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(900, 620);
        Size = new Size(1120, 760);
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
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
            Padding = new Padding(14), BackColor = BackColor
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));

        var heading = new Panel { Dock = DockStyle.Fill, BackColor = BackColor };
        heading.Controls.Add(new Label
        {
            Text = "INSPETOR DE MEMÓRIA", AutoSize = true, Location = new Point(2, 0),
            Font = new Font("Segoe UI Semibold", 17F, FontStyle.Bold),
            ForeColor = Color.FromArgb(72, 220, 130)
        });
        heading.Controls.Add(new Label
        {
            Text = "Leitura em tempo real • sem escrita na memória do jogo",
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
        _processes.Width = 280;
        _processes.DropDownStyle = ComboBoxStyle.DropDownList;
        StyleControl(_processes);
        _processes.SelectedIndexChanged += (_, _) => SelectProcess();
        processBar.Controls.Add(_processes);
        var refresh = StyledButton("Atualizar processos", 145);
        refresh.Click += (_, _) => RefreshProcesses();
        processBar.Controls.Add(refresh);
        var scan = StyledButton("Listar regiões", 125);
        scan.Click += (_, _) => ScanRegions();
        processBar.Controls.Add(scan);
        root.Controls.Add(processBar, 0, 1);

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill, SplitterDistance = 360, BackColor = BackColor,
            FixedPanel = FixedPanel.Panel1
        };
        var regionPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            BackColor = Color.FromArgb(15, 24, 18), Padding = new Padding(8)
        };
        regionPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        regionPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        regionPanel.Controls.Add(StyledLabel("REGIÕES DE MEMÓRIA LEGÍVEIS"), 0, 0);
        _regions.Dock = DockStyle.Fill;
        _regions.IntegralHeight = false;
        _regions.BackColor = Color.FromArgb(9, 15, 11);
        _regions.ForeColor = Color.FromArgb(205, 230, 211);
        _regions.BorderStyle = BorderStyle.FixedSingle;
        _regions.Font = new Font("Consolas", 9F);
        _regions.SelectedIndexChanged += (_, _) =>
        {
            if (_regions.SelectedItem is MemoryRegion region)
                _address.Text = "0x" + region.Base.ToString("X");
        };
        regionPanel.Controls.Add(_regions, 0, 1);
        split.Panel1.Controls.Add(regionPanel);

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            Padding = new Padding(10), BackColor = Color.FromArgb(15, 24, 18)
        };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));

        var readBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false, BackColor = right.BackColor,
            Padding = new Padding(0, 4, 0, 0)
        };
        readBar.Controls.Add(StyledLabel("Endereço:"));
        _address.Width = 190;
        _address.Text = "0x0";
        StyleControl(_address);
        readBar.Controls.Add(_address);
        readBar.Controls.Add(StyledLabel("Bytes:"));
        _length.Minimum = 16;
        _length.Maximum = 512;
        _length.Increment = 16;
        _length.Value = 128;
        _length.Width = 65;
        StyleControl(_length);
        readBar.Controls.Add(_length);
        var read = StyledButton("Ler", 72);
        read.Click += (_, _) => ReadMemoryAtAddress();
        readBar.Controls.Add(read);
        right.Controls.Add(readBar, 0, 0);

        _memoryText.Dock = DockStyle.Fill;
        _memoryText.Multiline = true;
        _memoryText.ReadOnly = true;
        _memoryText.WordWrap = false;
        _memoryText.ScrollBars = ScrollBars.Both;
        _memoryText.BackColor = Color.FromArgb(7, 12, 9);
        _memoryText.ForeColor = Color.FromArgb(143, 232, 164);
        _memoryText.BorderStyle = BorderStyle.FixedSingle;
        _memoryText.Font = new Font("Consolas", 10F);
        right.Controls.Add(_memoryText, 0, 1);

        _status.Dock = DockStyle.Fill;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.ForeColor = Color.FromArgb(151, 177, 158);
        _status.Text = "Selecione o processo SM64CoopDX e liste as regiões.";
        right.Controls.Add(_status, 0, 2);
        split.Panel2.Controls.Add(right);
        root.Controls.Add(split, 0, 2);

        root.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "Modo somente leitura. Endereços e valores dependem da versão/build do jogo.",
            ForeColor = Color.FromArgb(130, 157, 138),
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 3);
        Controls.Add(root);
    }

    private static Label StyledLabel(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = Color.FromArgb(190, 216, 198),
        Margin = new Padding(4, 7, 5, 0)
    };

    private static Button StyledButton(string text, int width)
    {
        var button = new Button
        {
            Text = text, Width = width, Height = 30, FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(24, 55, 35), ForeColor = Color.FromArgb(220, 245, 226),
            Margin = new Padding(4, 0, 4, 0)
        };
        button.FlatAppearance.BorderColor = Color.FromArgb(48, 150, 83);
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(33, 83, 49);
        return button;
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
            _status.Text = "Nenhum processo sm64coopdx.exe encontrado.";
            _memoryText.Clear();
            _regions.Items.Clear();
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
        _memoryText.Clear();
        _status.Text = _processHandle == IntPtr.Zero
            ? $"Não foi possível abrir PID {item.Id} para leitura. Erro Win32: {Marshal.GetLastWin32Error()}."
            : $"Conectado ao PID {item.Id}. Clique em “Listar regiões”.";
    }

    private void ScanRegions()
    {
        if (_processHandle == IntPtr.Zero)
        {
            _status.Text = "Selecione um processo válido primeiro.";
            return;
        }

        _regions.Items.Clear();
        ulong address = 0;
        int count = 0;
        ulong maxAddress = IntPtr.Size == 8 ? 0x00007FFFFFFEFFFFUL : 0x7FFEFFFFUL;
        int mbiSize = Marshal.SizeOf<MemoryBasicInformation>();

        while (address < maxAddress && count < 20000)
        {
            UIntPtr queried = VirtualQueryEx(_processHandle, new IntPtr(unchecked((long)address)),
                out MemoryBasicInformation info, (UIntPtr)mbiSize);
            if (queried == UIntPtr.Zero) break;

            ulong baseAddress = unchecked((ulong)info.BaseAddress.ToInt64());
            ulong size = info.RegionSize.ToUInt64();
            if (size == 0) break;

            if (info.State == MemCommit && IsReadable(info.Protect))
            {
                _regions.Items.Add(new MemoryRegion(baseAddress, size, info.Protect, info.Type));
                count++;
            }

            ulong next = baseAddress + size;
            if (next <= address) break;
            address = next;
        }

        _status.Text = $"{count:N0} regiões legíveis encontradas no PID {_selectedPid}. Selecione uma região e clique em Ler.";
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
        int actual = checked((int)bytesRead.ToUInt64());
        if (!ok && actual == 0)
        {
            _status.Text = $"Falha na leitura. Erro Win32: {Marshal.GetLastWin32Error()}. A região pode ter mudado ou não estar acessível.";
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
        _status.Text = $"Lidos {actual} de {requested} bytes em 0x{address:X}. Atualize a leitura para consultar novamente.";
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

    private sealed record ProcessItem(int Id, string Title)
    {
        public override string ToString() => string.IsNullOrWhiteSpace(Title)
            ? $"sm64coopdx.exe  (PID {Id})" : $"sm64coopdx.exe — {Title}  (PID {Id})";
    }
}