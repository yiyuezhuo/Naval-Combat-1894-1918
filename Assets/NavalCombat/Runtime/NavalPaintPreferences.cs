using UnityEngine;
using UnityEngine.UIElements;

namespace NavalCombat.Unity;

// The display preference is independent of the ship and fleet colours in a save.
public static class NavalPaintPreferences
{
    const string Key = "Naval.EnhancedPaint";
    static bool? enhanced;

    public static bool Enhanced
    {
        get => enhanced ??= PlayerPrefs.GetInt(Key, 0) == 1;
        set
        {
            if (Enhanced == value) return;
            enhanced = value;
            PlayerPrefs.SetInt(Key, value ? 1 : 0);
            PlayerPrefs.Save();
        }
    }

    public static DropdownField CreateField()
    {
        string T(string key) => NavalText.Instance.Text("Ui.ShipPaint." + key);
        return new DropdownField(T("Title"), new() { T("Realistic"), T("Enhanced") }, Enhanced ? 1 : 0)
        {
            name = "shipPaint", tooltip = T("Hint")
        };
    }
}
