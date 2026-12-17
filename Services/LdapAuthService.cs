using System;
using System.Diagnostics;
using System.DirectoryServices.AccountManagement;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Hub.Models;

namespace Hub.Services;

public sealed class LdapAuthService
{
    private static readonly TimeSpan TcpTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Vérifie que le contrôleur de domaine Active Directory est joignable :
    /// connexion TCP sur le port LDAP (389) puis bind LDAP.
    /// Le ping ICMP n'est pas utilisé : il est souvent filtré par les pare-feux.
    /// </summary>
    public bool IsReachable(string domain)
    {
        if (string.IsNullOrWhiteSpace(domain)) return false;

        // 1) Test rapide : port LDAP d'au moins un contrôleur (résolution DNS du domaine)
        if (!IsTcpPortOpen(domain, 389))
        {
            Trace.WriteLine($"LDAP 389 injoignable pour {domain}");
            return false;
        }

        // 2) Test LDAP : bind anonyme pour s'assurer que le contrôleur de domaine répond
        try
        {
            using var context = new PrincipalContext(ContextType.Domain, domain);
            _ = context.ConnectedServer;
            return true;
        }
        catch (PrincipalServerDownException ex)
        {
            Trace.WriteLine($"AD unreachable ({domain}): {ex.Message}");
            return false;
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"AD reachability check error ({domain}): {ex.Message}");
            return false;
        }
    }

    public AuthenticatedUser? Authenticate(string domain, string username, string password)
    {
        if (string.IsNullOrWhiteSpace(domain) || string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return null;
        }

        var normalizedUser = NormalizeUserName(username);

        try
        {
            using var context = new PrincipalContext(ContextType.Domain, domain);

            if (!context.ValidateCredentials(normalizedUser, password,
                    ContextOptions.Negotiate | ContextOptions.Signing | ContextOptions.Sealing))
            {
                Trace.WriteLine($"LDAP authentication failed for user {normalizedUser} in domain {domain}.");
                return null;
            }

            using var principal = UserPrincipal.FindByIdentity(context, IdentityType.SamAccountName, normalizedUser)
                                  ?? UserPrincipal.FindByIdentity(context, IdentityType.UserPrincipalName, normalizedUser);

            if (principal?.Sid is null)
            {
                throw new InvalidOperationException("SID utilisateur introuvable apres authentification LDAP.");
            }

            return new AuthenticatedUser
            {
                DisplayName = principal.DisplayName ?? normalizedUser,
                SamAccountName = principal.SamAccountName ?? normalizedUser,
                SidValue = principal.Sid.Value
            };
        }
        catch (PrincipalServerDownException ex)
        {
            Trace.WriteLine($"LDAP server unreachable: {ex}");
            throw new InvalidOperationException("Le serveur Active Directory est inaccessible.", ex);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"LDAP authentication error: {ex}");
            throw;
        }
    }

    private static bool IsTcpPortOpen(string host, int port)
    {
        IPAddress[] addresses;
        try
        {
            addresses = Dns.GetHostAddresses(host);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Résolution DNS de {host} impossible : {ex.Message}");
            return false;
        }

        foreach (var address in addresses)
        {
            try
            {
                using var client = new TcpClient(address.AddressFamily);
                var connect = client.ConnectAsync(address, port);
                if (Task.WaitAny([connect], TcpTimeout) == 0 && client.Connected)
                    return true;
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"TCP {address}:{port} : {ex.Message}");
            }
        }
        return false;
    }

    /// <summary>
    /// "DOMAINE\jdupont" → "jdupont" ; "jdupont@company.lan" conservé (UPN) ; sinon inchangé.
    /// </summary>
    public static string NormalizeUserName(string username)
    {
        var trimmed = username.Trim();

        if (trimmed.Contains("\\", StringComparison.Ordinal))
        {
            var parts = trimmed.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            return parts[^1];
        }

        return trimmed;
    }
}
