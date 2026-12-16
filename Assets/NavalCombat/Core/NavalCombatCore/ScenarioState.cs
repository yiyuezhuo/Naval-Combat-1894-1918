using System.Collections.Generic;
using System.Data;
using System.Linq;
using System;
// using SunCalcNet;
using SunCalcSharp;
using CoreUtils;

namespace NavalCombatCore
{
    public enum DayNightLevel
    {
        Day,
        Night,
        Twilight,
    }

    public class SunState
    {
        public double azimuthDeg;
        public double altitudeDeg;
        public DayNightLevel GetDayNightLevel()
        {
            // if (altitudeDeg > 5)
            //     return DayNightLevel.Day;
            // else if (altitudeDeg > 0)
            //     return DayNightLevel.Twilight;
            if (altitudeDeg > 0)
                return DayNightLevel.Day;
            else if (altitudeDeg > -6)
                return DayNightLevel.Twilight;
            return DayNightLevel.Night;
        }
    }

    public enum MoonlightMode { Automatic, Moonlit, Moonless }

    public readonly struct MoonState
    {
        public readonly double AzimuthDeg, AltitudeDeg, LitFraction, Transmission, Strength;

        public MoonState(double azimuth, double altitude, double fraction, double transmission)
        {
            AzimuthDeg = azimuth;
            AltitudeDeg = altitude;
            LitFraction = fraction;
            Transmission = transmission;
            // Relative illumination for gameplay, normalized to a clear full moon overhead.
            Strength = transmission * fraction * fraction * Math.Max(0, Math.Sin(altitude * Math.PI / 180));
        }

        public bool ProvidesMoonlight => Strength >= .12;
    }

    public enum VisibilityDescription
    {
        DenseFog, // Code: 0-2, 0%
        LightFog, // Code 3, 1-3%
        ThinFog, // Code 4, 3-5%
        Haze, // Code 5, 5-8%
        LightHaze, // Code 6, 8-18%
        Clear, // Code 7, 18-37%
        VeryClear1, // Code 8, 37-60%
        VeryClear2, // Code 8, 60-85%
        ExceptionallyClear // Code 9, 85%-95%
    }

    public partial class ScenarioState
    {
        public DateTime dateTime = new DateTime(1894, 9, 17, 4, 30, 0, DateTimeKind.Utc); // 4:30 +8 (TZ) => 12:30, thus begin time of the Battle of Yalu river
        public DateTime beginDateTime;
        // public DateTime dateTime = DateTime.Now;
        // public DateTime dateTime = DateTime.UtcNow;
        // public DateTime dateTime = new DateTime(2013, 3, 5, 0, 0, 0, DateTimeKind.Utc);
        // public DateTime dateTime = new DateTime(2013, 9, 7, 0, 0, 0, DateTimeKind.Utc);
        // public DateTime dateTime = new DateTime(2013, 9, 7, 4, 30, 0, DateTimeKind.Utc);
        // public DateTime dateTime = new DateTime(2013, 9, 17, 4, 30, 0, DateTimeKind.Utc);
        public VisibilityDescription visibility = VisibilityDescription.ExceptionallyClear;
        public int seaStateBeaufort;
        public bool hasMoonlight = true; // Authored value in legacy scenarios.
        public bool automaticMoonlight;
        [System.Xml.Serialization.XmlIgnore]
        public MoonlightMode Moonlight
        {
            get => automaticMoonlight ? MoonlightMode.Automatic : hasMoonlight ? MoonlightMode.Moonlit : MoonlightMode.Moonless;
            set
            {
                automaticMoonlight = value == MoonlightMode.Automatic;
                if (!automaticMoonlight) hasMoonlight = value == MoonlightMode.Moonlit;
            }
        }

        long illuminationMinute = -1;
        double illuminatedFraction;

        public MoonState GetMoonState(LatLon location)
        {
            var utc = DateTime.SpecifyKind(dateTime, DateTimeKind.Utc);
            long minute = utc.Ticks / TimeSpan.TicksPerMinute;
            if (minute != illuminationMinute)
            {
                illuminatedFraction = MoonCalc.GetMoonIllumination(new DateTime(minute * TimeSpan.TicksPerMinute, DateTimeKind.Utc)).Fraction;
                illuminationMinute = minute;
            }
            var pos = MoonCalc.GetMoonPosition(utc, location.LatDeg, location.LonDeg);
            double transmission = visibility switch
            {
                VisibilityDescription.DenseFog => .02,
                VisibilityDescription.LightFog => .07,
                VisibilityDescription.ThinFog => .20,
                VisibilityDescription.Haze => .40,
                VisibilityDescription.LightHaze => .65,
                VisibilityDescription.Clear => .85,
                _ => 1,
            };
            return new MoonState((pos.Azimuth * 180 / Math.PI + 180) % 360,
                pos.Altitude * 180 / Math.PI, illuminatedFraction, transmission);
        }

        public bool HasMoonlightAt(LatLon location) =>
            automaticMoonlight ? GetMoonState(location).ProvidesMoonlight : hasMoonlight;
        public bool surpriseAttack;
        public double awakeDistanceYards;

        // public string description;
        public GlobalString globalDescription = new();

        public SimulationClock weaponSimulationAssignmentClock = new() { intervalSeconds = 120 }; // In default setting, ship replan its course per 2 min.
        // public SimulationClock obstacleAvoidCheckClock = new() { intervalSeconds = 20 };
        public SimulationClock obstacleAvoidCheckClock = new() { intervalSeconds = 1 };
        
        public bool doingStep;
        public bool firstLoaded; // if false, loading will trigger First Load Scenario Trigger and set to true. Save Edit will set it back to false in the file.
        // public int referenceTimeZoneOffset = +8; // +8 timezone
        public bool firstRemainOneOperationalFleet; // TODO: Add it to UI?
        // public DateTimeOffset GetReferenceTimeZoneDateTimeOffset()
        // {
        //     var dateTimeOffset = new DateTimeOffset(dateTime);
        //     return dateTimeOffset.ToOffset(TimeSpan.FromHours(referenceTimeZoneOffset));
        // }
        public bool firstDisengaged;
        public bool firstReachEndDateTime;

        public bool hasEndDateTime;
        public DateTime endDateTime = new DateTime(1895, 4, 17, 0, 0, 0, DateTimeKind.Utc);

        public PictureReference backgroundPictureReference = new();

        public bool disableFirstRemainOneOperationalFleetPrompt;
        public string acknowledgedMobilitySituation;
        public bool resolveImmobileShips;
        public bool immobileShipRuleChosen;
        public bool sinkOnStructuralDamage = true;
        public bool structuralDamageRuleChosen;
        public bool disableStartupAIDialog;
        public VictoryStatusBaseline initialVictoryStatusBaseline;

        public void FillBeginDateTimeIfMissing()
        {
            if (beginDateTime == default)
                beginDateTime = dateTime;
        }

        public void ResetEditSaveRelatedStates()
        {
            firstLoaded = false;
            firstRemainOneOperationalFleet = false;
            firstDisengaged = false;
            firstReachEndDateTime = false;
            initialVictoryStatusBaseline = null;
        }

        public static double GetTimeZoneOffset(double longitude)
        {
            var intervals = 24d;
            var degreesPerInterval = 360d / intervals;
            return (double)Math.Round(longitude / degreesPerInterval);
        }

        public static DateTimeOffset GetDateTimeOffset(DateTime time, double longitude)
        {
            var offset = GetTimeZoneOffset(longitude);
            var dateTimeOffset = new DateTimeOffset(time);
            return dateTimeOffset.ToOffset(TimeSpan.FromHours(offset));
        }

        public DateTime GetLocalDateTime(double longitude)
        {
            return dateTime.AddHours(GetTimeZoneOffset(longitude));
        }

        public static DateTimeOffset GetLocalDateTimeOffset(double longitude, DateTime time)
        {
            var dateTimeOffset = new DateTimeOffset(time);
            return dateTimeOffset.ToOffset(TimeSpan.FromHours(GetTimeZoneOffset(longitude)));
        }

        public SunState GetSunPosition(LatLon latLon) => NavalUtils.GetSunPosition(dateTime, latLon);
        
        // public SunState GetSunPosition(LatLon latLon)
        // {
        //     // var dt = dateTime;
        //     // var validDateTime = new DateTime(2025, dt.Month, dt.Day, dt.Hour, dt.Minute, dt.Second); // SunCalc's support year range is limited, so we reproject the year. However this will introduce little error.
        //     // var dt = GetLocalDateTime(latLon.LonDeg);
        //     var dt = dateTime;
        //     var sunPos = SunCalc.GetPosition(dt, latLon.LatDeg, latLon.LonDeg);
        //     var azimuthDeg = (sunPos.Azimuth / 2 / Math.PI * 360 + 180) % 360;
        //     var altitudeDeg = sunPos.Altitude / 2 / Math.PI * 360;
        //     return new SunState()
        //     {
        //         azimuthDeg = (double)azimuthDeg,
        //         altitudeDeg = (double)altitudeDeg
        //     };
        // }

        public void Step(double deltaSeconds)
        {
            dateTime = dateTime.AddSeconds(deltaSeconds);
        }

        // void Test()
        // {
        //     SunCalc.GetSunPosition()
        // }
    }
}
