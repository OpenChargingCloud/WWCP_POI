/*
 * Copyright (c) 2014-2026 GraphDefined GmbH <achim.friedland@graphdefined.com>
 * This file is part of WWCP POI <https://github.com/OpenChargingCloud/WWCP_POI>
 *
 * Licensed under the Affero GPL license, Version 3.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.gnu.org/licenses/agpl.html
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

#region Usings

using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Numerics;
using System.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using NUnit.Framework;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests.Sync
{

    /// <summary>
    /// Whether the clients of WWCP_POI given no check of their caller's ask if the certificate of a server is revoked:
    /// a chain of a root and a server certificate naming a revocation list served here on the loopback, judged as a
    /// handshake that found nothing wrong with it hands it over.
    /// </summary>
    [TestFixture]
    public class ServerCertificateRevocationTests
    {

        #region Data

        private Lists lists = default!;

        #endregion

        #region SetUp / TearDown

        [SetUp]
        public void StartTheLists()
        {
            lists = new Lists();
        }

        [TearDown]
        public void StopTheLists()
        {
            lists?.Dispose();
        }

        #endregion


        #region (class) Lists

        /// <summary>
        /// Revocation lists over HTTP on the loopback, each at a URL of its own, so that no cache of the machine answers
        /// for another test.
        /// </summary>
        private sealed class Lists : IDisposable
        {

            private readonly TcpListener                           listener;
            private readonly CancellationTokenSource               stop    = new ();
            private readonly ConcurrentDictionary<String, Byte[]>  served  = new ();

            public Int32  Port  { get; }

            public Lists()
            {
                listener  = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                Port      = ((IPEndPoint) listener.LocalEndpoint).Port;
                _         = Task.Run(Accept);
            }

            public String NewURL()
                => $"http://127.0.0.1:{Port}/{Guid.NewGuid():N}.crl";

            public void Put(String URL, Byte[] List)
                => served[new Uri(URL).AbsolutePath] = List;

            private async Task Accept()
            {
                while (!stop.IsCancellationRequested)
                {

                    TcpClient client;

                    try
                    {
                        client = await listener.AcceptTcpClientAsync(stop.Token);
                    }
                    catch
                    {
                        return;
                    }

                    _ = Task.Run(() => Answer(client));

                }
            }

            private async Task Answer(TcpClient Client)
            {
                using (Client)
                {
                    try
                    {

                        var stream   = Client.GetStream();
                        var request  = new StringBuilder();
                        var buffer   = new Byte[1024];

                        while (!request.ToString().Contains("\r\n\r\n"))
                        {

                            var read = await stream.ReadAsync(buffer, stop.Token);
                            if (read == 0)
                                return;

                            request.Append(Encoding.ASCII.GetString(buffer, 0, read));

                        }

                        var path = request.ToString().Split(' ', 3) is [ _, var target, _ ]
                                       ? new Uri(new Uri("http://127.0.0.1/"), target).AbsolutePath
                                       : "";

                        var body = served.GetValueOrDefault(path);
                        var head = body is null
                                       ? "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                                       : $"HTTP/1.1 200 OK\r\nContent-Type: application/pkix-crl\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";

                        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), stop.Token);

                        if (body is not null)
                            await stream.WriteAsync(body, stop.Token);

                    }
                    catch
                    { }
                }
            }

            public void Dispose()
            {
                stop.Cancel();
                listener.Stop();
            }

        }

        #endregion

        #region (private static) Root() / Server(Root, List) / ListOf(Root, Revoked) / ChainOf(Root, Server)

        private static X509Certificate2 Root()
        {

            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var request = new CertificateRequest("CN=POI Revocation Test CA", key, HashAlgorithmName.SHA256);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

            return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));

        }

        /// <summary>
        /// The certificate of a server, naming the root's list at the given URL.
        /// </summary>
        private static X509Certificate2 Server(X509Certificate2  Root,
                                               String            List)
        {

            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var request = new CertificateRequest("CN=hub.example", key, HashAlgorithmName.SHA256);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([ new Oid("1.3.6.1.5.5.7.3.1") ], false));
            request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(Root, true, false));
            request.CertificateExtensions.Add(CertificateRevocationListBuilder.BuildCrlDistributionPointExtension([ List ]));

            return request.Create(Root, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(10), Guid.NewGuid().ToByteArray());

        }

        private static Byte[] ListOf(X509Certificate2           Root,
                                     params X509Certificate2[]  Revoked)
        {

            var builder = new CertificateRevocationListBuilder();

            foreach (var certificate in Revoked)
                builder.AddEntry(certificate, DateTimeOffset.UtcNow.AddHours(-1), X509RevocationReason.KeyCompromise);

            return builder.Build(Root,
                                 BigInteger.One,
                                 DateTimeOffset.UtcNow.AddDays(1),
                                 HashAlgorithmName.SHA256,
                                 thisUpdate: DateTimeOffset.UtcNow.AddHours(-1));

        }

        /// <summary>
        /// The chain a handshake trusting the given root hands over, built without asking for revocation.
        /// </summary>
        private static X509Chain ChainOf(X509Certificate2  Root,
                                         X509Certificate2  Server)
        {

            var chain = new X509Chain();
            chain.ChainPolicy.TrustMode       = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.RevocationMode  = X509RevocationMode.NoCheck;
            chain.ChainPolicy.CustomTrustStore.Add(Root);

            Assert.That(chain.Build(Server), Is.True, "The test chain was not built.");

            return chain;

        }

        #endregion


        #region A_server_whose_certificate_is_not_revoked_is_gone_ahead_with()

        /// <summary>
        /// Its certificate not on the list of its root: gone ahead with.
        /// </summary>
        [Test]
        public void A_server_whose_certificate_is_not_revoked_is_gone_ahead_with()
        {

            using var root    = Root();
            var list          = lists.NewURL();
            using var server  = Server(root, list);
            lists.Put(list, ListOf(root));

            using var chain   = ChainOf(root, server);

            Assert.Multiple(() => {
                Assert.That(ServerCertificateRevocation.WhyRefused(server, chain, SslPolicyErrors.None),  Is.Null);
                Assert.That(ServerCertificateRevocation.Validate  (this, server, chain, SslPolicyErrors.None),  Is.True);
            });

        }

        #endregion

        #region A_server_whose_certificate_is_revoked_is_refused()

        /// <summary>
        /// Its certificate on the list of its root: refused, though the machine trusts the root.
        /// </summary>
        [Test]
        public void A_server_whose_certificate_is_revoked_is_refused()
        {

            using var root    = Root();
            var list          = lists.NewURL();
            using var server  = Server(root, list);
            lists.Put(list, ListOf(root, server));

            using var chain   = ChainOf(root, server);

            Assert.Multiple(() => {
                Assert.That(ServerCertificateRevocation.WhyRefused(server, chain, SslPolicyErrors.None),
                            Is.EqualTo("the certificate of the server is not to be trusted: its certificate is revoked"));
                Assert.That(ServerCertificateRevocation.Validate  (this, server, chain, SslPolicyErrors.None),  Is.False);
            });

        }

        #endregion

        #region A_list_out_of_reach_is_not_held_against_a_server()

        /// <summary>
        /// The list of its root not to be had: gone ahead with, and not waited for longer than the revocation wait.
        /// </summary>
        [Test]
        public void A_list_out_of_reach_is_not_held_against_a_server()
        {

            using var root    = Root();
            var list          = lists.NewURL();
            using var server  = Server(root, list);

            using var chain   = ChainOf(root, server);

            var stopwatch     = Stopwatch.StartNew();
            var refused       = ServerCertificateRevocation.WhyRefused(server, chain, SslPolicyErrors.None);
            stopwatch.Stop();

            Assert.Multiple(() => {
                Assert.That(refused,            Is.Null);
                Assert.That(stopwatch.Elapsed,  Is.LessThan(ServerCertificateRevocation.RevocationWait + TimeSpan.FromSeconds(10)));
            });

        }

        #endregion

        #region What_the_handshake_found_wrong_is_refused()

        /// <summary>
        /// Another name, or a chain this machine does not trust: refused, without asking anybody.
        /// </summary>
        [Test]
        public void What_the_handshake_found_wrong_is_refused()
        {

            using var root    = Root();
            var list          = lists.NewURL();
            using var server  = Server(root, list);
            lists.Put(list, ListOf(root));

            using var chain   = ChainOf(root, server);

            Assert.Multiple(() => {
                Assert.That(ServerCertificateRevocation.WhyRefused(server, chain, SslPolicyErrors.RemoteCertificateNameMismatch),
                            Is.EqualTo("the certificate of the server is not for its name"));
                Assert.That(ServerCertificateRevocation.WhyRefused(server, chain, SslPolicyErrors.RemoteCertificateChainErrors),
                            Is.EqualTo("the certificate of the server is not to be trusted: RemoteCertificateChainErrors"));
                Assert.That(ServerCertificateRevocation.WhyRefused(null,   chain, SslPolicyErrors.None),
                            Is.EqualTo("the server sent no certificate"));
            });

        }

        #endregion

        #region The_clients_given_no_handler_ask()

        /// <summary>
        /// The handler of the clients given none asks so of every server.
        /// </summary>
        [Test]
        public void The_clients_given_no_handler_ask()
        {

            using var handler = ServerCertificateRevocation.NewHandler();

            Assert.That(handler.SslOptions.RemoteCertificateValidationCallback,
                        Is.EqualTo(new RemoteCertificateValidationCallback(ServerCertificateRevocation.Validate)));

        }

        #endregion

    }

}
