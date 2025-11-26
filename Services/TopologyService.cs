using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using MyWpfApp.Models; // فضای نام جدید

namespace MyWpfApp.Services
{
    public class FaultEvent
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string Cause { get; set; } = "";
        public string SourceDeviceId { get; set; } = "";
        public override string ToString() => $"{Timestamp:HH:mm:ss} - {SourceDeviceId}: {Cause}";
    }

    public class TopologyService
    {
        private readonly List<MyWpfApp.Models.NetworkNode> _nodes = new();
        private readonly List<FaultEvent> _events = new();
        private int _counter = 1;

        public List<MyWpfApp.Models.NetworkNode> GetAllNodes() => _nodes;
        public List<FaultEvent> GetFaultLog() => _events;

        // تغییر مهم: استفاده صریح از MyWpfApp.Models.DeviceType در ورودی متد
        public MyWpfApp.Models.NetworkNode AddNode(MyWpfApp.Models.DeviceType type, double x, double y, MyWpfApp.Models.NetworkNode parent = null)
        {
            var node = new MyWpfApp.Models.NetworkNode
            {
                X = x,
                Y = y,
                Parent = parent,
                Device = new MyWpfApp.Models.PowerDevice
                {
                    Type = type, // حالا هر دو طرف از یک جنس هستند
                    Name = $"{type}-{_counter:D2}",
                    SlaveId = _counter,
                    Protocol = MyWpfApp.Models.ProtocolType.DNP3,
                    RatedVoltageKV = 20.0
                }
            };
            _nodes.Add(node);
            _counter++;
            return node;
        }

        public void RemoveNode(MyWpfApp.Models.NetworkNode node)
        {
            if (node == null) return;
            var toRemove = GetDescendants(node);
            foreach (var c in toRemove)
                _nodes.Remove(c);
            _nodes.Remove(node);
        }

        private List<MyWpfApp.Models.NetworkNode> GetDescendants(MyWpfApp.Models.NetworkNode parent)
        {
            var list = new List<MyWpfApp.Models.NetworkNode>();
            foreach (var n in _nodes.Where(x => x.Parent == parent))
            {
                list.Add(n);
                list.AddRange(GetDescendants(n));
            }
            return list;
        }

        public void PropagateNetworkPhysics()
        {
            foreach (var node in _nodes)
            {
                if (node.Parent == null) continue;

                var parentDevice = node.Parent.Device;
                var childDevice = node.Device;

                // استفاده صریح از MyWpfApp.Models.CommStatus و SwitchState
                bool isOffline = parentDevice.Connection == MyWpfApp.Models.CommStatus.Offline;
                bool isOpen = parentDevice.BreakerState == MyWpfApp.Models.SwitchState.Open;

                if (isOffline || isOpen)
                {
                    childDevice.Voltage = 0;
                    childDevice.CurrentR = 0;
                    childDevice.CurrentS = 0;
                    childDevice.CurrentT = 0;
                    childDevice.ActivePower = 0;

                    if (!_events.Any(e => e.SourceDeviceId == parentDevice.Name && (DateTime.Now - e.Timestamp).TotalSeconds < 5))
                    {
                        _events.Add(new FaultEvent { Cause = "Power Cut due to Upstream Open", SourceDeviceId = parentDevice.Name });
                    }
                    continue;
                }

                double totalCurrent = childDevice.CurrentR + childDevice.CurrentS + childDevice.CurrentT;
                double drop = 0.001 * totalCurrent;
                childDevice.Voltage = Math.Max(parentDevice.Voltage - drop, 0);
            }
        }

        public double GetTotalPower()
        {
            return _nodes.Sum(n => n.Device.ActivePower);
        }

        public double GetStabilityIndex()
        {
            if (_nodes.Count == 0) return 100;
            var onlineNodes = _nodes.Count(n => n.Device.Connection == MyWpfApp.Models.CommStatus.Online);
            var stableVoltageNodes = _nodes.Count(n => Math.Abs(n.Device.Voltage - n.Device.RatedVoltageKV) < n.Device.RatedVoltageKV * 0.05);

            double availabilityScore = (double)onlineNodes / _nodes.Count * 50;
            double voltageScore = (double)stableVoltageNodes / _nodes.Count * 50;

            return availabilityScore + voltageScore;
        }
    }
}
