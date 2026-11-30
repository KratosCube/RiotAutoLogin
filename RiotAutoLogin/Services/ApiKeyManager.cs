using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RiotAutoLogin.Services
{
    public static class ApiKeyManager
    {
        private static readonly string ApiKeyFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            BuildChannel.DataDirectoryName, "apikey.txt");

        public static string GetApiKey()
        {
            try
            {
                if (File.Exists(ApiKeyFilePath))
                {
                    return File.ReadAllText(ApiKeyFilePath).Trim();
                }
                return string.Empty;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error reading API key: {ex.Message}");
                return string.Empty;
            }
        }

        public static bool IsReplacement(string? value) => !string.IsNullOrWhiteSpace(value) && !value.Contains('•');

        public static bool SaveApiKey(string apiKey) => SaveApiKey(apiKey, ApiKeyFilePath);

        internal static bool SaveApiKey(string apiKey, string filePath)
        {
            if (!IsReplacement(apiKey)) return false;
            string temporary = filePath + ".tmp";
            try
            {
                // Create directory if it doesn't exist.
                string directory = Path.GetDirectoryName(filePath);
                if (!Directory.Exists(directory) && directory != null)
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllText(temporary, apiKey.Trim());
                File.Move(temporary, filePath, overwrite: true);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error saving API key: {ex.Message}");
                return false;
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
