using System;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;

namespace ERP.NSQuell.Seguridad
{
    /// <summary>Hash unidireccional versionado y compatibilidad transitoria con el ERP anterior.</summary>
    public static class PasswordSegura
    {
        private const string Familia = "NSQ$PBKDF2-";
        private const string Algoritmo = "NSQ$PBKDF2-SHA256$";
        private const int Iteraciones = 600_000;
        private const int SaltBytes = 16;
        private const int HashBytes = 32;

        // Activar solo cuando TODOS los procesos que comparten la base soporten hashes.
        public static bool Habilitado(IConfiguration configuration) =>
            configuration.GetValue<bool>("Seguridad:ActivarHashContrasenas");

        public static string ParaGuardar(string password, bool habilitado) =>
            habilitado ? CrearHash(password) : password;

        public static string CrearHash(string password)
        {
            ArgumentNullException.ThrowIfNull(password);
            var salt = RandomNumberGenerator.GetBytes(SaltBytes);
            var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iteraciones,
                HashAlgorithmName.SHA256, HashBytes);
            try
            {
                return Algoritmo + Iteraciones.ToString(CultureInfo.InvariantCulture)
                    + "$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(hash);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(hash);
            }
        }

        public static bool EsHash(string? valor) =>
            valor?.StartsWith(Familia, StringComparison.Ordinal) == true;

        public static bool Verificar(string? guardada, string? proporcionada)
        {
            if (string.IsNullOrEmpty(guardada) || string.IsNullOrEmpty(proporcionada))
                return false;

            // Compatibilidad exacta con las contraseñas anteriores.
            if (!EsHash(guardada))
                return string.Equals(guardada, proporcionada, StringComparison.Ordinal);

            // Un hash no se admite como contraseña ni se compara como texto plano.
            if (!guardada.StartsWith(Algoritmo, StringComparison.Ordinal) || guardada.Length > 250)
                return false;

            var partes = guardada.Split('$');
            if (partes.Length != 5 ||
                !int.TryParse(partes[2], NumberStyles.None, CultureInfo.InvariantCulture,
                    out var iteraciones) ||
                iteraciones != Iteraciones)
                return false;

            try
            {
                var salt = Convert.FromBase64String(partes[3]);
                var esperado = Convert.FromBase64String(partes[4]);
                if (salt.Length != SaltBytes || esperado.Length != HashBytes)
                    return false;

                var calculado = Rfc2898DeriveBytes.Pbkdf2(proporcionada, salt,
                    iteraciones, HashAlgorithmName.SHA256, HashBytes);
                try
                {
                    return CryptographicOperations.FixedTimeEquals(esperado, calculado);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(calculado);
                }
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }
}
