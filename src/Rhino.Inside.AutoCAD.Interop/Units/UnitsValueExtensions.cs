using Autodesk.AutoCAD.DatabaseServices;

namespace Rhino.Inside.AutoCAD.Interop;

/// <summary>
/// Extension methods mapping AutoCAD <see cref="UnitsValue"/> (INSUNITS) to the Rhino
/// <see cref="UnitSystem"/>.
/// </summary>
public static class UnitsValueExtensions
{
    /// <summary>
    /// Converts an AutoCAD <see cref="UnitsValue"/> to its Rhino <see cref="UnitSystem"/>
    /// equivalent, matched by name.
    /// </summary>
    /// <returns>
    /// The equivalent <see cref="UnitSystem"/>, or <see cref="UnitSystem.Unset"/> when the
    /// value has no Rhino equivalent (for example <see cref="UnitsValue.Undefined"/>).
    /// </returns>
    public static UnitSystem ToRhinoUnitSystem(this UnitsValue unitsValue)
    {
        var parsed = Enum.TryParse(unitsValue.ToString(), out UnitSystem unitSystem);

        return parsed ? unitSystem : UnitSystem.Unset;
    }

    /// <summary>
    /// Converts an AutoCAD <see cref="UnitsValue"/> to the <see cref="UnitSystem"/> to stamp
    /// on an interchange file (3dm or DXF) so the receiving application does not rescale
    /// its contents.
    /// </summary>
    /// <returns>
    /// The equivalent <see cref="UnitSystem"/>, or <see cref="UnitSystem.None"/> when the
    /// drawing is unitless or its units have no Rhino equivalent, so the file is read
    /// as-is.
    /// </returns>
    public static UnitSystem ToInterchangeUnitSystem(this UnitsValue unitsValue)
    {
        var unitSystem = unitsValue.ToRhinoUnitSystem();

        return unitSystem is UnitSystem.Unset or UnitSystem.CustomUnits
            ? UnitSystem.None
            : unitSystem;
    }
}
