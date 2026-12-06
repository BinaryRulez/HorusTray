using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace HorusTray
{
    /// <summary>English / French strings. The Windows display language is used unless the user picked one in the menu.</summary>
    internal static class L
    {
        /// <summary>Effective language: "en" or "fr".</summary>
        public static string Lang { get; private set; } = "en";

        public static void Apply(string setting)
        {
            if (setting == "fr" || setting == "en") Lang = setting;
            else Lang = string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "fr", StringComparison.OrdinalIgnoreCase) ? "fr" : "en";
        }

        public static string T(string key, params object[] args)
        {
            var table = Lang == "fr" ? Fr : En;
            if (!table.TryGetValue(key, out var s) && !En.TryGetValue(key, out s)) s = key;
            return args.Length == 0 ? s : string.Format(CultureInfo.InvariantCulture, s, args);
        }

        /// <summary>Both tables must define the same keys (checked by --selftest in CI).</summary>
        public static bool TablesMatch() => En.Keys.OrderBy(k => k).SequenceEqual(Fr.Keys.OrderBy(k => k));

        private static readonly Dictionary<string, string> En = new Dictionary<string, string>
        {
            ["tooltip"] = "HorusTray - all icons visible",
            ["version"] = "HorusTray {0}",
            ["check_updates"] = "Check for updates",
            ["language"] = "Language / Langue",
            ["lang_auto"] = "Automatic (Windows language)",
            ["lang_en"] = "English",
            ["lang_fr"] = "Français",
            ["about"] = "Website (GitHub)",
            ["quit"] = "Quit (and don't start with Windows)",
            ["installed_title"] = "HorusTray is installed",
            ["installed_text"] = "Every notification area icon now stays visible, new ones included. HorusTray starts with Windows; right-click the eye for options.",
            ["updated_title"] = "HorusTray updated",
            ["updated_text"] = "You now have version {0}.",
            ["update_none"] = "You have the latest version ({0}).",
            ["update_available_title"] = "Update available",
            ["update_available_text"] = "HorusTray {0} is available (you have {1}).\n\nInstall it now? HorusTray restarts automatically.",
            ["update_failed"] = "Update failed: {0}",
            ["update_check_failed"] = "Could not check for updates: {0}",
            ["uninstall_title"] = "Uninstall HorusTray",
            ["uninstall_confirm"] = "Uninstall HorusTray?\n\nWindows will go back to hiding the icons it chooses to hide.",
            ["uninstall_done"] = "HorusTray has been uninstalled.",
            ["install_failed"] = "Installation failed: {0}",
        };

        private static readonly Dictionary<string, string> Fr = new Dictionary<string, string>
        {
            ["tooltip"] = "HorusTray - toutes les icônes visibles",
            ["version"] = "HorusTray {0}",
            ["check_updates"] = "Rechercher une mise à jour",
            ["language"] = "Language / Langue",
            ["lang_auto"] = "Automatique (langue de Windows)",
            ["lang_en"] = "English",
            ["lang_fr"] = "Français",
            ["about"] = "Site web (GitHub)",
            ["quit"] = "Quitter (et ne plus démarrer avec Windows)",
            ["installed_title"] = "HorusTray est installé",
            ["installed_text"] = "Toutes les icônes de la zone de notification restent visibles, même les nouvelles. HorusTray démarre avec Windows ; clic droit sur l'œil pour les options.",
            ["updated_title"] = "HorusTray mis à jour",
            ["updated_text"] = "Vous avez maintenant la version {0}.",
            ["update_none"] = "Vous avez la dernière version ({0}).",
            ["update_available_title"] = "Mise à jour disponible",
            ["update_available_text"] = "HorusTray {0} est disponible (vous avez la {1}).\n\nL'installer maintenant ? HorusTray redémarre automatiquement.",
            ["update_failed"] = "La mise à jour a échoué : {0}",
            ["update_check_failed"] = "Impossible de rechercher une mise à jour : {0}",
            ["uninstall_title"] = "Désinstaller HorusTray",
            ["uninstall_confirm"] = "Désinstaller HorusTray ?\n\nWindows recommencera à masquer les icônes qu'il choisit de masquer.",
            ["uninstall_done"] = "HorusTray a été désinstallé.",
            ["install_failed"] = "L'installation a échoué : {0}",
        };
    }
}
