namespace Egida.Domain.Usuarios;

/// <summary>
/// Política mínima de contraseñas para cuentas creadas o cambiadas desde ÉGIDA: 12 a 128 caracteres, con al
/// menos una mayúscula, una minúscula y un dígito.
/// </summary>
public static class PoliticaContrasenas
{
    public const int Minimo = 12;
    public const int Maximo = 128;

    public const string Descripcion =
        "La contraseña debe tener entre 12 y 128 caracteres e incluir mayúscula, minúscula y dígito.";

    /// <summary>Lista de incumplimientos (vacía si la contraseña es válida).</summary>
    public static IReadOnlyList<string> Incumplimientos(string? contrasena)
    {
        var errores = new List<string>();
        if (string.IsNullOrEmpty(contrasena))
        {
            errores.Add("La contraseña es obligatoria.");
            return errores;
        }
        if (contrasena.Length < Minimo) errores.Add($"Debe tener al menos {Minimo} caracteres.");
        if (contrasena.Length > Maximo) errores.Add($"Debe tener como máximo {Maximo} caracteres.");
        if (!contrasena.Any(char.IsUpper)) errores.Add("Debe incluir al menos una letra mayúscula.");
        if (!contrasena.Any(char.IsLower)) errores.Add("Debe incluir al menos una letra minúscula.");
        if (!contrasena.Any(char.IsDigit)) errores.Add("Debe incluir al menos un dígito.");
        return errores;
    }

    public static bool Cumple(string? contrasena) => Incumplimientos(contrasena).Count == 0;
}
