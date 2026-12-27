using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;

internal static class HardwareSensors
{
    internal sealed class Snapshot
    {
        public string gpuName, cpuSource;
        public double? gpuTemp, gpuLoad, vramUsed, vramTotal, fanPercent, cpuTemp, liquidTemp;
        public readonly List<Fan> fans = new List<Fan>();
    }

    internal sealed class Fan
    {
        public string name;
        public int rpm;
    }

    internal static Snapshot Read()
    {
        var result = new Snapshot();
        try { ReadNvidia(result); }
        catch (System.ComponentModel.Win32Exception) { }
        catch (IOException) { }
#if FANCONTROL
        // 客户端依赖可选，缺失或服务离线时保留 NVIDIA 读数。
        try
        {
            if (File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FanControl.IPC.dll")))
                ReadFanControl(result);
        }
        catch (Exception) { }
#endif
        return result;
    }

    private static void ReadNvidia(Snapshot result)
    {
        string tool = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
        if (!File.Exists(tool)) return;
        const string args = "-i 0 --query-gpu=name,temperature.gpu,utilization.gpu,memory.used,memory.total,fan.speed --format=csv,noheader,nounits";
        using (var query = Process.Start(new ProcessStartInfo(tool, args) {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true
        }))
        {
            if (!query.WaitForExit(2000) || query.ExitCode != 0) return;
            var line = query.StandardOutput.ReadLine();
            if (String.IsNullOrEmpty(line)) return;
            var values = line.Split(',');
            if (values.Length != 6) return;
            result.gpuName = values[0].Trim();
            result.gpuTemp = Reading(values[1]);
            result.gpuLoad = Reading(values[2]);
            result.vramUsed = Reading(values[3]);
            result.vramTotal = Reading(values[4]);
            // nvidia-smi 的 fan.speed 是目标百分比，不能用它推算转速。
            result.fanPercent = Reading(values[5]);
        }
    }

    private static double? Reading(string text)
    {
        double number;
        return Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number)
            ? Math.Round(number, 1) : (double?)null;
    }

#if FANCONTROL
    // 延迟 JIT 对 FanControl 的引用，使没有该组件的机器也能打开健康中心。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadFanControl(Snapshot result)
    {
        var client = FanControl.IPC.IPCFactory.GetSensorClient();
        var reply = client.GetAllSensors(new GetAllSensorsRequest(), deadline: DateTime.UtcNow.AddSeconds(1));
        foreach (var sensor in reply.Sensors)
        {
            if (sensor.Value == null || !sensor.Value.HasValue) continue;
            double value = sensor.Value.Value;
            if (Double.IsNaN(value) || Double.IsInfinity(value)) continue;
            if (sensor.Type == SensorMessageType.Temperature)
            {
                if (sensor.Name == "CPU Package" || sensor.Name == "Core (Tctl/Tdie)")
                {
                    result.cpuTemp = Math.Round(value, 1);
                    result.cpuSource = sensor.Name;
                }
                else if (sensor.Name == "Liquid") result.liquidTemp = Math.Round(value, 1);
                else if (sensor.Name == "GPU" && !result.gpuTemp.HasValue)
                {
                    result.gpuTemp = Math.Round(value, 1);
                    result.gpuName = sensor.Origin;
                }
            }
            else if (sensor.Type == SensorMessageType.Rpm && value >= 0)
            {
                string name = sensor.Name;
                if (sensor.Identifier.StartsWith("/lpc/", StringComparison.OrdinalIgnoreCase))
                {
                    // 主板也会上报没有接线的空闲插口。
                    if (value == 0) continue;
                    name = name.Replace("Fan #", "主板风扇 ");
                }
                else if (name == "Pump") name = "水泵";
                else if (name == "Fans") name = "冷排风扇";
                else if (name.StartsWith("Fan ") && name.Contains(" - NVIDIA"))
                    name = "显卡风扇 " + name.Split(' ')[1];
                result.fans.Add(new Fan { name = name, rpm = (int)Math.Round(value) });
            }
        }
    }
#endif
}
