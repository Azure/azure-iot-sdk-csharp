// Copyright (c) Microsoft. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Azure.Devices.Client.Edge;
using Microsoft.Azure.Devices.Client.Transport.Mqtt;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.Azure.Devices.Client.Test.Edge
{
    [TestClass]
    [TestCategory("Unit")]
    public class CustomCertificateValidatorTest
    {
        private const string certificatesString =
            "-----BEGIN CERTIFICATE-----\n" +
            "MIIBiDCCAS2gAwIBAgIFWks8LR4wCgYIKoZIzj0EAwIwNjEUMBIGA1UEAwwLcmlv\n" +
            "dGNvcmVuZXcxETAPBgNVBAoMCE1TUl9URVNUMQswCQYDVQQGEwJVUzAgFw0xNzAx\n" +
            "MDEwMDAwMDBaGA8zNzAxMDEzMTIzNTk1OVowNjEUMBIGA1UEAwwLcmlvdGNvcmVu\n" +
            "ZXcxETAPBgNVBAoMCE1TUl9URVNUMQswCQYDVQQGEwJVUzBZMBMGByqGSM49AgEG\n" +
            "CCqGSM49AwEHA0IABLVS6bK+QMm+HZ0247Nm+JmnERuickBXTj6rydcP3WzVQNBN\n" +
            "pvcQ/4YVrPp60oiYRxZbsPyBtHt2UCAC00vEXy+jJjAkMA4GA1UdDwEB/wQEAwIH\n" +
            "gDASBgNVHRMBAf8ECDAGAQH/AgECMAoGCCqGSM49BAMCA0kAMEYCIQDEjs2PoZEi\n" +
            "/yAQNj2Vji9RthQ33HG/QdL12b1ABU5UXgIhAPJujG/c/S+7vcREWI7bQcCb31JI\n" +
            "BDhWZbt4eyCvXZtZ\n" +
            "-----END CERTIFICATE-----\n";

        [TestMethod]
        public void TestSetupCertificateValidation_Mqtt_ShouldSucceed()
        {
            ITransportSettings[] transportSettings = { new MqttTransportSettings(TransportType.Mqtt_Tcp_Only) };
            var certs = TrustBundleProvider.ParseCertificates(certificatesString);
            var customCertificateValidator = CustomCertificateValidator.Create(certs, transportSettings);

            Assert.IsNotNull(((MqttTransportSettings)transportSettings[0]).RemoteCertificateValidationCallback);
        }

        [TestMethod]
        public void TestSetupCertificateValidation_Amqp_ShouldSucceed()
        {
            ITransportSettings[] transportSettings = new ITransportSettings[] { new AmqpTransportSettings(TransportType.Amqp_Tcp_Only) };
            var certs = TrustBundleProvider.ParseCertificates(certificatesString);
            var customCertificateValidator = CustomCertificateValidator.Create(certs, transportSettings);

            Assert.IsNotNull(((AmqpTransportSettings)transportSettings[0]).RemoteCertificateValidationCallback);
        }

        [TestMethod]
        public void TestSetupCertificateValidation_Mqtt_CallbackAlreadySet_ShouldSucceed()
        {
            var certs = TrustBundleProvider.ParseCertificates(certificatesString);

            var setting = new MqttTransportSettings(TransportType.Mqtt_Tcp_Only);
            RemoteCertificateValidationCallback callback = (sender, certificate, chain, sslPolicyErrors) =>
                {
                    return true;
                };
            setting.RemoteCertificateValidationCallback = callback;
            ITransportSettings[] transportSettings = new ITransportSettings[] { setting };
            var customCertificateValidator = CustomCertificateValidator.Create(certs, transportSettings);

            Assert.AreEqual(setting.RemoteCertificateValidationCallback, callback);
        }

        [TestMethod]
        public void TestSetupCertificateValidation_Amqp_CallbackAlreadySet_ShouldSucceed()
        {
            var certs = TrustBundleProvider.ParseCertificates(certificatesString);

            var setting = new AmqpTransportSettings(TransportType.Amqp_Tcp_Only);
            RemoteCertificateValidationCallback callback = (sender, certificate, chain, sslPolicyErrors) =>
            {
                return true;
            };
            setting.RemoteCertificateValidationCallback = callback;
            ITransportSettings[] transportSettings = new ITransportSettings[] { setting };
            var customCertificateValidator = CustomCertificateValidator.Create(certs, transportSettings);

            Assert.IsNotNull(((AmqpTransportSettings)transportSettings[0]).RemoteCertificateValidationCallback);
        }

        [TestMethod]
        public void ValidateCertificate_ChainSignedByTrustedRoot_ShouldSucceed()
        {
            byte[] serial = { 0x12, 0x34, 0x56, 0x78, 0x11, 0x22, 0x33, 0x44 };
            using RSA rootKey = RSA.Create(2048);
            using X509Certificate2 trustedRoot = CreateRootCertificate(rootKey, serial);
            using X509Certificate2 leaf = CreateLeafCertificate(trustedRoot, rootKey);
            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;

            bool isValid = CustomCertificateValidator.ValidateCertificate(trustedRoot, leaf, chain, SslPolicyErrors.RemoteCertificateChainErrors);

            Assert.IsTrue(isValid);
        }

        [TestMethod]
        public void ValidateCertificate_ForgedRootWithSameIssuerAndSerial_ShouldFail()
        {
            byte[] serial = { 0x12, 0x34, 0x56, 0x78, 0x11, 0x22, 0x33, 0x44 };
            using RSA trustedRootKey = RSA.Create(2048);
            using RSA forgedRootKey = RSA.Create(2048);
            using X509Certificate2 trustedRoot = CreateRootCertificate(trustedRootKey, serial);
            using X509Certificate2 forgedRoot = CreateRootCertificate(forgedRootKey, serial);
            using X509Certificate2 forgedLeaf = CreateLeafCertificate(forgedRoot, forgedRootKey);

            // Sanity check that the forged root is indistinguishable from the trusted root by X509Certificate.Equals.
            Assert.IsTrue(trustedRoot.Equals(forgedRoot));

            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            // Simulate the attacker sending its forged root as part of the server's certificate chain.
            chain.ChainPolicy.ExtraStore.Add(forgedRoot);

            bool isValid = CustomCertificateValidator.ValidateCertificate(trustedRoot, forgedLeaf, chain, SslPolicyErrors.RemoteCertificateChainErrors);

            Assert.IsFalse(isValid);
        }

        private static X509Certificate2 CreateRootCertificate(RSA key, byte[] serial)
        {
            var subject = new X500DistinguishedName("CN=Azure IoT Edge CA");
            var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));

            return request.Create(
                subject,
                X509SignatureGenerator.CreateForRSA(key, RSASignaturePadding.Pkcs1),
                DateTimeOffset.UtcNow.AddDays(-1),
                DateTimeOffset.UtcNow.AddYears(1),
                serial);
        }

        private static X509Certificate2 CreateLeafCertificate(X509Certificate2 issuer, RSA issuerKey)
        {
            using RSA leafKey = RSA.Create(2048);
            var request = new CertificateRequest("CN=edgehub", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));

            return request.Create(
                issuer.SubjectName,
                X509SignatureGenerator.CreateForRSA(issuerKey, RSASignaturePadding.Pkcs1),
                DateTimeOffset.UtcNow.AddHours(-1),
                DateTimeOffset.UtcNow.AddMonths(1),
                new byte[] { 0x01, 0x02, 0x03, 0x04 });
        }
    }
}
