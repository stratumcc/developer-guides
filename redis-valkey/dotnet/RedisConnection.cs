using System;
using System.Configuration;
using System.Linq;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Web.Http;
using StackExchange.Redis;

public static class RedisConnection
{
    // One multiplexer for the whole application, created on first use.
    private static readonly Lazy<ConnectionMultiplexer> Shared =
        new Lazy<ConnectionMultiplexer>(Connect);

    public static ConnectionMultiplexer Instance => Shared.Value;

    private static ConnectionMultiplexer Connect()
    {
        var settings = ConfigurationManager.AppSettings;
        var options = new ConfigurationOptions
        {
            Password = Environment.GetEnvironmentVariable("REDIS_PASSWORD"),
            Ssl = true,
            SslProtocols = SslProtocols.Tls12,
            ConnectTimeout = 3000,
            SyncTimeout = 3000,
            AbortOnConnectFail = false, // so Lazy never caches a failure
        };
        options.EndPoints.Add(settings["Redis:Host"], 6379); // HA endpoint
        var ca = new X509Certificate2(settings["Redis:CaFile"]);
        options.CertificateValidation +=
            (sender, cert, chain, errors) => IsFromClusterCa(cert, errors, ca);
        return ConnectionMultiplexer.Connect(options);
    }

    // Accepts the certificate only if its chain ends at the cluster CA.
    // The HA address is not in the node certificates, so a name mismatch
    // is allowed.
    private static bool IsFromClusterCa(
        X509Certificate cert, SslPolicyErrors errors, X509Certificate2 ca)
    {
        const SslPolicyErrors allowed =
            SslPolicyErrors.RemoteCertificateNameMismatch
            | SslPolicyErrors.RemoteCertificateChainErrors;
        if (cert == null || (errors & ~allowed) != 0)
        {
            return false;
        }
        using (var chain = new X509Chain())
        {
            chain.ChainPolicy.ExtraStore.Add(ca);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.VerificationFlags =
                X509VerificationFlags.AllowUnknownCertificateAuthority;
            if (!chain.Build(new X509Certificate2(cert)))
            {
                return false;
            }
            var root = chain.ChainElements[chain.ChainElements.Count - 1];
            return root.Certificate.Thumbprint == ca.Thumbprint
                && chain.ChainStatus.All(s =>
                    s.Status == X509ChainStatusFlags.NoError
                    || s.Status == X509ChainStatusFlags.UntrustedRoot);
        }
    }
}

public class VisitsController : ApiController
{
    public long Get()
    {
        return RedisConnection.Instance.GetDatabase().StringIncrement("visits");
    }
}
