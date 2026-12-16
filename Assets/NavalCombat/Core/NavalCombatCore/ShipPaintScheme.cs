using CoreUtils;

namespace NavalCombatCore
{
    // Serialized by name in scenarios and by value in Campaign saves.
    public enum ShipPaintScheme
    {
        Auto = 0,
        NeutralGrey = 1,
        JapaneseWarGrey = 2,
        JapaneseHome1902 = 3,
        RussianBlackYellow = 4,
        BritishHomeBuff = 5
    }

    public static class ShipPaintRules
    {
        public static ShipPaintScheme National(Country owner, int year, bool atWar, ShipType type)
        {
            bool major = type is ShipType.Battleship or ShipType.LightCruiser or ShipType.ArmoredCruiser;
            if (owner == Country.Japan)
            {
                if (atWar && year >= 1903 && type is not (ShipType.Transport or ShipType.Repair
                    or ShipType.ArmedMerchantCruiser or ShipType.LandBattery))
                    return ShipPaintScheme.JapaneseWarGrey;
                if (!atWar && major && year is 1901 or 1902)
                    return ShipPaintScheme.JapaneseHome1902;
            }
            if (owner == Country.Britain && !atWar && major && year >= 1890 && year < 1903)
                return ShipPaintScheme.BritishHomeBuff;
            return ShipPaintScheme.NeutralGrey;
        }

        public static ShipPaintScheme Battle(ShipLog ship, int startYear)
        {
            if (ship.paintScheme != ShipPaintScheme.Auto) return ship.paintScheme;
            var design = ship.shipClass;
            for (var group = ((IShipGroupMember)ship).GetParentGroup(); group != null;
                 group = ((IShipGroupMember)group).GetParentGroup())
            {
                if (group.paintScheme != ShipPaintScheme.Auto &&
                    (group.paintShipTypes == null || group.paintShipTypes.Count == 0 ||
                     group.paintShipTypes.Contains(design.type)))
                    return group.paintScheme;
            }
            return National(design.country, startYear, true, design.type);
        }
    }
}
