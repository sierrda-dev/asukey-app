# Génère des bases KeePass de test (pip install pykeepass).
import os, pykeepass
from pykeepass import create_database
out = os.path.join(os.path.dirname(__file__), '../../tests/Asukey.Tests/Vectors')
kp = create_database(os.path.join(out, 'test.kdbx'), password='KeePass-Test-2026')
web = kp.add_group(kp.root_group, 'Internet')
e = kp.add_entry(web, 'GitHub', 'erc', 'gh-P@ss-é', url='https://github.com', notes='Ligne 1\nLigne 2')
e.set_custom_property('Code PIN', '1234', protect=True)
e.otp = 'otpauth://totp/GitHub:erc?secret=JBSWY3DPEHPK3PXP&issuer=GitHub'
e.save_history(); e.password = 'gh-nouveau'; 
kp.add_entry(kp.root_group, 'Banque', 'moi', 'B4nque!', url='https://banque.fr')
kp.attach = None
kp.save()
k2 = pykeepass.PyKeePass(os.path.join(out, 'test.kdbx'), password='KeePass-Test-2026')
print('version', k2.version, 'kdf', k2.kdf_algorithm, 'cipher', k2.encryption_algorithm, 'entries', len(k2.entries))
