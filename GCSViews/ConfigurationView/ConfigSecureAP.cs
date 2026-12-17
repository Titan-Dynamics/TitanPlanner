using System;
using System.IO;
using System.Windows.Forms;
using MissionPlanner.Controls;
using MissionPlanner.Controls.Logs;
using MissionPlanner.Utilities;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.OpenSsl;

namespace MissionPlanner.GCSViews.ConfigurationView
{
    /// <summary>
    /// Setup's Security page: secure boot's keys, and the bootloader and firmware signed with them (<see cref="SignedFW"/>),
    /// in the order they are needed, with what it is all for.
    /// </summary>
    public class ConfigSecureAP : UserControl
    {
        private const string Guide = "https://ardupilot.org/dev/docs/secure-firmware.html";

        private readonly ActionCard _key, _bootloader, _firmware;
        private AsymmetricCipherKeyPair keyPair;

        public ConfigSecureAP()
        {
            _key = new ActionCard("Your key",
                "The private key signs your firmware, and the public key goes in the bootloader. Create them once, and keep the " +
                "private key file safe and to yourself: it can't be recovered, and you need it to sign every update and to turn " +
                "secure boot off again.", 1,
                ActionCard.Button<MyButton>("Create Key", CreateKey),
                ActionCard.Button<SecondaryButton>("Open Key", () => Try(_key, OpenKey)));
            _bootloader = new ActionCard("Bootloader",
                "Puts your public key, beside ArduPilot's own, in a secure bootloader (.bin) and saves it as a new file. Install " +
                "that once, with Load File on the Install Firmware page and the board in DFU mode. From then on the board only " +
                "runs signed firmware.", 2,
                ActionCard.Button<MyButton>("Sign Bootloader", () => Try(_bootloader, SignBootloader))) {Enabled = false};
            _firmware = new ActionCard("Firmware",
                "Signs a firmware file (.apj) and saves it as a new one, to install with Load File on the Install Firmware page. " +
                "Every version you install has to be signed.", 3,
                ActionCard.Button<MyButton>("Sign Firmware", () => Try(_firmware, SignFirmware))) {Enabled = false};

            var page = new CardPage("Security", "Make a flight controller run only firmware you have signed (secure boot).");
            page.Add(new ActionCard("What this is for",
                "Normally, anyone with a USB cable can put any firmware on a flight controller. With secure boot, its bootloader " +
                "checks who signed the firmware each time it starts, and doesn't run it if it wasn't signed with a key it knows. " +
                "Vendors use it to keep the vehicles they sell, and their Remote ID, from being tampered with.\n\n" +
                "You don't need it to fly, or to install and update ArduPilot. It is for firmware and bootloaders you build " +
                "yourself with ArduPilot's secure boot options: the ones from the Install Firmware page can't be signed.", 0,
                ActionCard.Button<SecondaryButton>("Read the Guide", () => System.Diagnostics.Process.Start(Guide))), 20);
            page.AddHeading("Sign your firmware");
            page.Add(_key);
            page.Add(_bootloader);
            page.Add(_firmware);
            Controls.Add(page);
            Name = "ConfigSecureAP";
        }

        // a file it can't use is said on the card
        private static void Try(ActionCard card, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                card.SetResult("That file can't be used: " + ex.Message, StatusTone.Error);
            }
        }

        private static string PickFile(string filter)
        {
            using (var dialog = new OpenFileDialog {Filter = filter + "|" + filter})
                return dialog.ShowDialog() == DialogResult.OK ? dialog.FileName : null;
        }

        private static string PublicKey(AsymmetricCipherKeyPair keys)
        {
            return Convert.ToBase64String(((Ed25519PublicKeyParameters) keys.Public).GetEncoded());
        }

        private void UseKey(AsymmetricCipherKeyPair keys, string file)
        {
            keyPair = keys;
            _key.SetResult("Using " + Path.GetFileName(file) + ". Its public key is " + PublicKey(keys));
            _bootloader.Enabled = _firmware.Enabled = true;
        }

        private void OpenKey()
        {
            var file = PickFile("*.pem;*.dat");
            if (file != null)
                OpenKey(file);
        }

        private void OpenKey(string file)
        {
            var pem = File.ReadAllText(file);
            if (pem.Contains("PRIVATE_KEYV1"))
            {
                pem = pem.Replace("PRIVATE_KEYV1:", "");
                var keyap = Convert.FromBase64String(pem);
                UseKey(SignedFW.GenerateKey(keyap), file);
            }
            else
            {
                PemReader pr = new PemReader(new StringReader(pem));
                var key = pr.ReadObject() as Ed25519PrivateKeyParameters;
                if (key == null)
                    throw new Exception("it has no private key.");
                UseKey(new AsymmetricCipherKeyPair(key.GeneratePublicKey(), key), file);
            }
        }

        private void SignBootloader()
        {
            Sign(_bootloader, "*.bin", file => SignedFW.CreateSignedBL(keyPair, file));
        }

        private void SignFirmware()
        {
            Sign(_firmware, "*.apj", file => SignedFW.CreateSignedAPJ(keyPair, file));
        }

        private static void Sign(ActionCard card, string filter, Func<string, byte[]> sign)
        {
            var file = PickFile(filter);
            if (file != null)
                SignFile(card, file, sign);
        }

        // the signed copy goes beside the file
        private static void SignFile(ActionCard card, string file, Func<string, byte[]> sign)
        {
            byte[] output;
            try
            {
                output = sign(file);
            }
            catch (Exception ex) when (ex.Message.Contains("descriptor not found"))
            {
                throw new Exception("it wasn't built with ArduPilot's secure boot options.", ex);
            }

            var signed = Path.Combine(Path.GetDirectoryName(file),
                Path.GetFileNameWithoutExtension(file) + "-signed" + Path.GetExtension(file));
            File.WriteAllBytes(signed, output);
            card.SetResult("Saved as " + Path.GetFileName(signed) + ", beside the file you picked.");
        }

        private void CreateKey()
        {
            using (var sfd = new SaveFileDialog {DefaultExt = ".pem", Filter = "*.pem|*.pem"})
            {
                if (sfd.ShowDialog() == DialogResult.OK)
                    Try(_key, () => CreateKey(sfd.FileName));
            }
        }

        private void CreateKey(string file)
        {
            var keys = SignedFW.GenerateKey();

            TextWriter textWriter = new StringWriter();
            PemWriter pemWriter = new PemWriter(textWriter);
            pemWriter.WriteObject(keys);
            pemWriter.Writer.Flush();
            File.WriteAllText(file, pemWriter.Writer.ToString());

            File.WriteAllText(file.Replace(".pem", "_private_key.dat"), "PRIVATE_KEYV1:" + Convert.ToBase64String(((Ed25519PrivateKeyParameters) keys.Private).GetEncoded()));
            File.WriteAllText(file.Replace(".pem", "_public_key.dat"), "PUBLIC_KEYV1:" + PublicKey(keys));

            UseKey(keys, file);
            CustomMessageBox.Show("Protect your private key, if lost there is no method to get it back.");
        }
    }
}
