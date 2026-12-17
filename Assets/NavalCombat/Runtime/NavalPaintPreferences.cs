using CoreUtils;
using NavalCombatCore;
using UnityEngine;
using UnityEngine.UIElements;

namespace NavalCombat.Unity;

// Values also define the dropdown order. The old on/off preference used 1 for the early livery.
public enum NavalPaintMode { Realistic = 0, Early = 1, Enhanced = 2 }

// The display preference is independent of the ship and fleet colours in a save.
public static class NavalPaintPreferences
{
    const string Key = "Naval.EnhancedPaint";
    static NavalPaintMode? mode;

    public static NavalPaintMode Mode
    {
        get => mode ??= PlayerPrefs.GetInt(Key, (int)NavalPaintMode.Enhanced) switch
        {
            0 => NavalPaintMode.Realistic,
            1 => NavalPaintMode.Early,
            _ => NavalPaintMode.Enhanced
        };
        set
        {
            if ((uint)value > (uint)NavalPaintMode.Enhanced || Mode == value) return;
            mode = value;
            PlayerPrefs.SetInt(Key, (int)value);
            PlayerPrefs.Save();
        }
    }

    // First year using the regular scheme even in peacetime. A fleet-wide approximation:
    // refits were staggered and overseas stations sometimes kept their own colours.
    static int StandardGreyYear(Country navy) => navy switch
    {
        Country.Germany => 1896, // Home fleet. Overseas ships kept white and buff until 1910.
        Country.Britain => 1903,
        Country.China => 1903, // Estimated from the Hai Tien class.
        Country.Japan => 1904,
        Country.Spain => 1904,
        Country.Italy => 1905,
        Country.Russia => 1906,
        Country.France => 1908,
        Country.UnitedStates => 1909,
        Country.Portugal => 1910,
        Country.Chile => 1911,
        Country.AustriaHungary => 1914,
        _ => 1910 // Approximation for navies without a known transition date.
    };

    public static bool UseEarly(ShipClass design, int year = 0, Country owner = Country.General)
    {
        if (design.type == ShipType.LandBattery) return false;
        if (Mode != NavalPaintMode.Enhanced) return Mode == NavalPaintMode.Early;
        if (year <= 0) year = design.referenceYear;
        return year > 0 && year < StandardGreyYear(owner == Country.General ? design.country : owner);
    }

    public static DropdownField CreateField()
    {
        string T(string key) => NavalText.Instance.Text("Ui.ShipPaint." + key);
        return new DropdownField(T("Title"), new() { T("Realistic"), T("Early"), T("Enhanced") }, (int)Mode)
        {
            name = "shipPaint", tooltip = T("Hint")
        };
    }
}
