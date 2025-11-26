using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using MyWpfApp.Models;

namespace MyWpfApp.Services
{
    /// <summary>
    /// سرویس ذخیره‌سازی هوشمند توپولوژی شبکه و داده‌های آموزشی
    /// نسخه حرفه‌ای SCADA با متادیتا و آرشیو نسخه‌ها
    /// </summary>
    public class FileStorageService
    {
        private readonly JsonSerializerOptions _jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            // بسیار مهم: جلوگیری از خطای Circular Reference چون نودها به Parent خود اشاره می‌کنند
            ReferenceHandler = ReferenceHandler.Preserve 
        };

        private readonly string _backupDir = "Backups";

        public FileStorageService()
        {
            if (!Directory.Exists(_backupDir))
                Directory.CreateDirectory(_backupDir);
        }

        // مدل ذخیره ترکیبی برای متادیتا + توپولوژی
        private class ScadaSnapshot
        {
            public string Timestamp { get; set; } = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            public string OperatorName { get; set; } = Environment.UserName;
            public double TotalPowerKW { get; set; }
            public double StabilityIndex { get; set; }
            public List<NetworkNode> Nodes { get; set; } = new();
        }

        /// <summary>
        /// ذخیره توپولوژی فعلی در فایل JSON با بکاپ و متادیتا
        /// </summary>
        public void SaveToFile(List<NetworkNode> nodes, string fileName)
        {
            try
            {
                if (nodes == null || nodes.Count == 0)
                    throw new Exception("❌ توپولوژی برای ذخیره‌سازی خالی است.");

                // محاسبه مقادیر برای ذخیره در اسنپ‌شات
                double totalPower = nodes.Sum(n => n.Device?.ActivePower ?? 0);
                
                var snapshot = new ScadaSnapshot
                {
                    Nodes = nodes,
                    TotalPowerKW = totalPower,
                    StabilityIndex = 0.95 // مقدار پیش‌فرض یا محاسبه شده
                };

                string jsonData = JsonSerializer.Serialize(snapshot, _jsonOptions);
                File.WriteAllText(fileName, jsonData);

                // ایجاد نسخه پشتیبان با تاریخ
                string backupName = Path.Combine(_backupDir, $"network_{DateTime.Now:yyyyMMdd_HHmm}.json");
                File.WriteAllText(backupName, jsonData);

                Console.WriteLine($"✅ توپولوژی در '{fileName}' ذخیره شد و بکاپ '{backupName}' ساخته شد.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ خطا در ذخیره فایل: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// بارگذاری توپولوژی از فایل اصلی یا بکاپ
        /// </summary>
        public List<NetworkNode> LoadFromFile(string fileName)
        {
            try
            {
                if (!File.Exists(fileName))
                {
                    Console.WriteLine("⚠ فایل اصلی یافت نشد، آخرین بکاپ بررسی می‌شود...");
                    fileName = Directory.GetFiles(_backupDir, "network_*.json")
                                        .OrderByDescending(f => f)
                                        .FirstOrDefault();

                    if (fileName == null)
                        throw new FileNotFoundException("هیچ فایل بکاپی در سیستم یافت نشد.");
                }

                string jsonData = File.ReadAllText(fileName);
                var snapshot = JsonSerializer.Deserialize<ScadaSnapshot>(jsonData, _jsonOptions);
                
                if (snapshot == null || snapshot.Nodes == null)
                    throw new Exception("❌ فایل نامعتبر یا خالی است.");

                Console.WriteLine($"✅ فایل '{Path.GetFileName(fileName)}' بارگذاری شد. نودها: {snapshot.Nodes.Count}");
                Console.WriteLine($"🕒 زمان ذخیره: {snapshot.Timestamp}, اپراتور: {snapshot.OperatorName}");
                
                return snapshot.Nodes;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ خطا در بارگذاری فایل: {ex.Message}");
                return new List<NetworkNode>();
            }
        }

        /// <summary>
        /// دریافت آخرین فایل‌های بکاپ برای مرور تاریخی سیستم
        /// </summary>
        public List<string> GetBackupHistory()
        {
            try
            {
                return Directory.GetFiles(_backupDir, "network_*.json")
                                .OrderByDescending(f => f)
                                .Take(10)
                                .ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        /// <summary>
        /// حذف بکاپ‌های قدیمی‌تر از ۷ روز برای مدیریت حافظه
        /// </summary>
        public void CleanupOldBackups()
        {
            try
            {
                foreach (var file in Directory.GetFiles(_backupDir, "*.json"))
                {
                    var creationTime = File.GetCreationTime(file);
                    if ((DateTime.Now - creationTime).TotalDays > 7)
                        File.Delete(file);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"⚠ خطا در حذف بکاپ‌های قدیمی: {ex.Message}");
            }
        }
    }
}
