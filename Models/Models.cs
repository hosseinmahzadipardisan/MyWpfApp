using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace MyWpfApp.Models
{
    // =============================================================
    // 1. ENUMS
    // =============================================================

    public enum DeviceType
    {
        Substation,
        Recloser,
        Sectionalizer,
        Fuse,
        CapacitorBank
    }

    public enum ProtocolType
    {
        DNP3,
        ModbusRTU,
        ModbusTCP,
        IEC60870_5_104,
        IEC61850
    }

    public enum CommStatus
    {
        Online,
        Offline,
        Error
    }

    public enum SwitchState
    {
        Open,
        Closed,
        Tripped,
        Invalid
    }

    public enum ControlMode
    {
        Local,
        Remote
    }

    // =============================================================
    // 2. POWER DEVICE
    // =============================================================

    public class PowerDevice
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get; set; } = "New Device";
        public DeviceType Type { get; set; } = DeviceType.Substation;

        public ProtocolType Protocol { get; set; } = ProtocolType.DNP3;
        public int SlaveId { get; set; } = 1;
        public string IpAddress { get; set; } = "192.168.1.10";

        public double RatedVoltageKV { get; set; } = 20.0;
        public double RatedCurrentA { get; set; } = 630.0;
        public double PowerFactor { get; set; } = 0.93;

        public double Voltage { get; set; }
        public double CurrentR { get; set; }
        public double CurrentS { get; set; }
        public double CurrentT { get; set; }
        public double ActivePower { get; set; }

        public CommStatus Connection { get; set; } = CommStatus.Online;
        public SwitchState BreakerState { get; set; } = SwitchState.Closed;
        public ControlMode Mode { get; set; } = ControlMode.Remote;

        public bool IsBatteryLow { get; private set; }
        public bool IsLowGasPressure { get; private set; }

        private readonly Random _rand = new();
        private int _tick;

        public void SimulateData()
        {
            _tick++;

            if (_tick % 20 == 0 && _rand.NextDouble() < 0.05)
                Connection = CommStatus.Offline;
            else if (Connection == CommStatus.Offline && _rand.NextDouble() < 0.2)
                Connection = CommStatus.Online;

            if (Connection == CommStatus.Offline) return;

            if (BreakerState == SwitchState.Open || BreakerState == SwitchState.Tripped)
            {
                Voltage = RatedVoltageKV;
                CurrentR = CurrentS = CurrentT = 0;
                ActivePower = 0;
                return;
            }

            double baseLoad = Type switch
            {
                DeviceType.Substation => RatedCurrentA * 0.7,
                DeviceType.Recloser => RatedCurrentA * 0.4,
                DeviceType.Sectionalizer => RatedCurrentA * 0.3,
                _ => RatedCurrentA * 0.2
            };

            double noise = _rand.NextDouble() * 0.05;
            CurrentR = baseLoad * (1 + noise);
            CurrentS = baseLoad * (1 - noise / 2);
            CurrentT = baseLoad * (1 + noise / 3);

            if (Voltage == 0) Voltage = RatedVoltageKV;
            Voltage += (_rand.NextDouble() * 0.1 - 0.05);

            double avgCurrent = (CurrentR + CurrentS + CurrentT) / 3;
            ActivePower = 1.732 * Voltage * avgCurrent * PowerFactor / 1000.0;

            if (_tick % 50 == 0) IsBatteryLow = _rand.NextDouble() < 0.02;
        }

        public static string GetEducationInfo(string deviceType)
        {
            return deviceType switch
            {
                "Substation" => "پست فوق توزیع: محل تبدیل سطح ولتاژ و تغذیه فیدرها.",
                "Recloser" => "ریکلوزر: کلید هوشمند با قابلیت وصل مجدد برای رفع خطای گذرا.",
                "Sectionalizer" => "سکسیونر: کلید جداکننده که در بی باری یا توسط ریکلوزر قطع می‌شود.",
                "Fuse" => "فیوز: وسیله حفاظتی ذوب شونده.",
                _ => "اطلاعات موجود نیست."
            };
        }
    }

    // =============================================================
    // 3. NETWORK NODE
    // =============================================================

    public class NetworkNode
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Width => 60;
        public double Height => 60;

        public PowerDevice Device { get; set; }
        public NetworkNode Parent { get; set; }

        public Point TopConnector => new(X + Width / 2, Y);
        public Point BottomConnector => new(X + Width / 2, Y + Height);

        public NetworkNode()
        {
            Device = new PowerDevice();
        }

        public NetworkNode(DeviceType type, double x, double y)
        {
            X = x;
            Y = y;
            Device = new PowerDevice { Type = type, Name = $"{type}-{new Random().Next(1, 99)}" };
        }

        public Brush GetStatusColor()
        {
            if (Device.Connection == CommStatus.Offline)
                return Brushes.Gray;

            if (Device.Connection == CommStatus.Error)
                return Brushes.Magenta;

            return Device.BreakerState switch
            {
                SwitchState.Closed => Brushes.Red,
                SwitchState.Open => Brushes.Green,
                SwitchState.Tripped => Brushes.Orange,
                _ => Brushes.Black
            };
        }

        public override string ToString()
        {
            return $"{Device.Name} [{Device.Protocol}]";
        }
    }
}
