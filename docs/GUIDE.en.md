# Welcome to asukey

asukey is a password manager for Windows 11. Your passwords stay **on your computer**, in an encrypted file: a scrambled file that only your password can read. You have no online account. There is no asukey server.

This guide follows a practical order: install, create the vault, import, connect the browser, then share or sync.

## 1. Install

There are two ways to install asukey: the Microsoft Store or GitHub.

### The easiest way: Microsoft Store

1. Open asukey in the Microsoft Store: https://apps.microsoft.com/detail/9PNJ014KZP63
2. Click **Get**.
3. When it's done, open asukey from the Start menu.

The Store then keeps asukey up to date by itself.

### The other way: GitHub

1. Open the asukey releases page on GitHub: https://github.com/sierrda-dev/asukey/releases/latest
2. Under **Assets**, download the file `asukey-…-setup.exe`. This is the installer: a single file to double-click.
3. Double-click that file.
4. Windows asks you to approve the publisher of asukey. Answer **Yes**. You only do this once per computer.
5. asukey opens. You'll find it in the Start menu afterwards.

If Windows shows “Windows protected your PC”: **More info › Run anyway**. The installer isn't signed yet by an authority that Windows recognizes.

After that, asukey offers you new versions itself. You can also update it by hand: download the new installer from the same GitHub page and double-click it. Your vault and settings are kept.

## 2. Create your vault

1. Choose a **master password** that is long and easy to remember. It's the only password you need to remember. Example of the shape: four random words, `turtle-storm-spoon-Lisbon`.
2. Save the **emergency kit** (PDF) and print it. It contains your **recovery key**, which you need if you forget the master password. Without the master password or the emergency kit, nobody can reopen the vault. If you skip this step, Sentinel reminds you. Do it as soon as you can: **Settings › Security**.
3. Your vault is saved in `Documents\asukey\asukey.vault` (or `Documents\Coffre\Coffre.vault` if it was created before the name change). An encrypted backup is made automatically every day.

> Nobody can recover your master password for you, not even the author of asukey. Keep the emergency kit somewhere safe, away from the computer if you can.

## 3. Import your passwords

1. In your browser or your old manager, export your passwords to a file.
2. In asukey: **Settings › Import and export › Import from…**.
3. Choose the line that matches the file you got (an export from Chrome, Edge or Firefox, or a file from another manager).
4. asukey adds the items to your vault.
5. Then delete the exported file. It often contains your passwords unencrypted, readable without any password.

In Chrome or Edge, the export is in **Settings › Passwords › Export**.

## 4. Add the browser extension

The extension fills in your logins in Chrome, Edge, Brave and Firefox. It can also use passkeys. A **passkey** lets you sign in without typing a password.

1. In asukey: **Settings › Browser › Install…**.
2. Choose your browser, then **Open the store**.
3. Install the extension from the browser's store.
4. In the extension, click **Connect to asukey**. asukey comes to the front and asks **Allow this browser?**. Accept.
5. If the one-click connection isn't possible: in asukey, **Settings › Browser**, copy the code, then enter it in the extension. The code is valid for 5 minutes.

asukey must be open for the extension to work. If the vault is locked, the extension offers to unlock it.

Opera, Vivaldi and other Chrome-based browsers use the Chrome extension.

### Passkeys without the extension (Windows 11)

With an up-to-date Windows 11 (November 2025 security update or later), asukey can become the Windows passkey manager. Websites, in every browser, and apps can then save and use their passkeys in asukey, with Windows Hello.

1. **Settings › Passkeys › Windows passkey manager**: turn the option on.
2. Windows opens **Settings › Accounts › Passkeys › Advanced options**: turn on **asukey**.
3. On a website, choose “Create a passkey”. Windows offers asukey. If the vault is locked, asukey opens and waits for your password or Windows Hello.

Passkeys saved by the extension and by Windows are the same: a passkey created on one side works on the other.

## 5. Share a vault

A shared vault is an encrypted file kept in a **synced folder** that all members can see (OneDrive, Google Drive, Dropbox, iCloud, pCloud, or a network folder). Each member opens it with their own key. The storage service can't read anything. Everything happens on the **Sharing** page in the sidebar.

### The person who shares

1. **Sharing** page › **New shared vault**: choose a template (Family, Couple, Team…), a name and where to keep it.
2. Enter the first name of the person you're inviting and what they'll be able to do (**Add and edit**, or **Only view and copy**).
3. asukey shows a **six-word code** and a message ready to send. Click **Copy message**, then paste it into a text, a chat or an email.
4. Share the `asukey\Partagés` folder with that person in OneDrive or Google Drive (right-click › Share, with permission to edit). The **Open folder** button takes you there.

Once the person has typed the code, asukey adds them to the vault the next time you open it, and tells you.

To share a vault you already have: right-click the vault › **Share this vault…**. To share a single item: the item's **Options** button › **Secure send…**. It creates an encrypted page for one person, with a code to pass on separately.

### The person invited

1. Add the shared folder to your OneDrive (“Shared with me” › **Add to my OneDrive**) or your Google Drive.
2. **Sharing** page › **I received an invitation**. asukey finds the invitation by itself. Type the six-word code.
3. **Compare the six identity emojis** with the person inviting you, in person or by phone. If they are identical, the invitation really comes from them.

You see the vault right away, read-only. If your role allows it, you'll be able to edit it once the owner has opened asukey.

Everyone's changes are merged automatically, even if two people edit the vault at the same time. The Sharing page shows who changed what. Removing a member changes the vault's key: that person no longer sees new items. An unused invitation expires by itself. You can also cancel it from the Sharing page.

## 6. Several devices and emergency access

- **Sync through a service**: **Settings › Sync**. You can connect OneDrive, Google Drive or Dropbox, enter a WebDAV server, or move the vault to a folder that is already synced. On the other computer, at first launch: **Yes, on another device**, then the same service and the same master password (and the secret key, if you have one). Changes made on one side appear on the other.
- **Sync without a cloud**: **Settings › Sync › Directly between your devices**. Your devices send each other the encrypted vault over the local network, with no cloud or server. Turn on **Sync over the local network**, then **Add a device…** shows a code. On the new device: **Yes, on another device › Over Wi-Fi, with a code**. Both must be on the same network, with asukey open and unlocked.
- **If the same item is edited on two devices** before they sync, asukey keeps both versions and lets you choose.
- **Emergency access**: someone close to you who uses asukey gives you their sharing code. **Settings › Emergency access › Add…** creates a `.coffre-secours` file that only they can open. Hand it over like a sealed envelope. When the day comes, they choose **Settings › Emergency access › Open a received emergency access** and get a copy of your vault (without attachments), protected by their own password.

## 7. Good to know

- **Updates**: when a new version comes out, asukey offers it with its new features. “Update now” installs it and reopens asukey. Your vault and settings are kept. The Microsoft Store version updates through the Store, the version installed from GitHub through asukey itself.
- **Home** gathers your favorites, recent items and the ones you open often. To copy a field from there in one click, open an item, hover over the field and click the pin. **Customize Home**, at the bottom of the page, sets the sections and their order.
- **Ctrl+Shift+Space** opens quick search from any app. Ask for a password, a 2FA code, a new password or an item to add: Enter copies, and it closes. **Ctrl+Shift+Enter** types the username and password into the app you were using. Change the shortcut in **Settings › Appearance › Quick search shortcut**.
- **The icon near the clock** (sometimes behind the arrow): a click opens quick search, a right-click lets you open, lock or quit asukey. While it is shown, closing the window leaves asukey open. **Settings › Appearance › Icon near the clock** removes it.
- **Right-click** an item in the list: copy, open the site, **show in large type** (to copy a password onto a TV or a console).
- **Windows Hello** (face, fingerprint, PIN): **Settings › Security**. A USB security key can also unlock asukey, if you add one.
- **Sentinel** points out passwords that are weak, reused or found in breaches, and guides you to change them one by one.
- A **2FA code** is a number that changes every 30 seconds. asukey can keep it next to the login and fill it in the browser. To add it: show the site's QR code, click **Edit**, add the **2FA code** field if it isn't there, then click its QR code icon. asukey reads it from the screen.
- **With the keyboard**, in an open item: **Ctrl+C** copies the username, **Ctrl+Shift+C** the password, **Ctrl+Alt+C** the 2FA code, **Ctrl+E** edits. **Shift+F1** shows all the shortcuts.
- asukey locks itself after a period of inactivity, and when you lock Windows.
- To uninstall: **Windows Settings › Apps › asukey › Uninstall**. Your vault file in Documents is not deleted.

## 8. Limits of this version

asukey hasn't had an independent security audit yet. An audit is a review of the code by outside specialists. Keep another copy of your important passwords (an export from your old manager, a printed emergency kit) until you're sure everything works for you.

Without a server, two things remain impossible: withdrawing remotely an emergency access you've already handed over, and enforcing a waiting period before it is used.
