# Privacy Policy

**Last Updated:** December 5, 2026  
**Software:** Island for Windows ("Island")  
**Publisher:** Nandan-D14 ("we", "us", "our")

Island is built with a **local-first privacy architecture**. We do not run a cloud database of your chats, notes, memories, or screen activity.

---

## 1. Data Stored 100% Locally on Your PC

All of your personal data stays on your Windows device inside `%APPDATA%\Island\`:

| Data | Local File | Protection |
| :--- | :--- | :--- |
| Google Gemini API Key & Phone Pairing Token | `ai.json` | Encrypted with Windows DPAPI (`CurrentUser`) |
| License Activation Cache | `license.dat` | Encrypted with Windows DPAPI (`CurrentUser`) |
| Personalization Profile (Name, Role, Tone, Instructions) | `profile.json` | Plain JSON on your PC (editable & clearable anytime) |
| AI Memories | `memory.json` | Plain JSON on your PC (editable & deletable anytime) |
| Notes, To-Dos, Shelf & Activity Log | Local app folder | Stored only on your PC |

We **never** upload your profile, memories, notes, to-dos, or activity logs to our servers. You can delete all of this data at any time via *Privacy → Forget everything*, *Personalization → Clear*, or by choosing to delete Island data during uninstallation.

---

## 2. Data Sent to Third-Party AI & Services (Only When You Use Them)

* **Google Gemini API:** When you type a prompt, start a voice session, or ask Island to look at your screen, your prompt, audio stream, or screenshot—along with your local personalization profile and saved memories—is sent directly from your PC to Google's Gemini API using your API key.
  * *Privacy protection:* Sensitive windows (password managers, banking sites, private/incognito windows) are automatically blacked out before screenshots are captured.
  * *Google's data handling:* Under Google's terms, free-tier API keys may be reviewed by Google to improve products; paid/billing-enabled API keys are not used to train Google's models.
* **Microphone & Screen:** Audio and screen frames are **never** recorded or transmitted silently in the background. They are captured only when you actively trigger voice or screen vision.
* **Weather:** If enabled, Island queries approximate city/coordinates from public IP geolocation (`ipwho.is` / `geojs.io`) and fetches forecasts from `open-meteo.com`.

---

## 3. Minimal Data Used for Paid License Verification

If you activate a **paid Island Pro license**, Island communicates with our license provider (e.g., Lemon Squeezy / payment server) solely to verify your license and enforce the **1-device limit**:

* **What is sent:**
  1. Your **License Key**
  2. A **one-way SHA-256 hashed Device ID** (derived locally from Windows `MachineGuid` and motherboard UUID). Raw hardware serials are **never** transmitted.
  3. Standard network metadata (**IP address**) received by the license server during activation/validation, used strictly for fraud and abuse prevention.
* **What is NOT sent:** No chat contents, no screenshots, no audio, no file names, no browsing history, and no personalization data.
* **Offline grace period:** Once verified, Island caches your activation locally (DPAPI-encrypted) and works offline for up to 7 days without contacting the license server.

---

## 4. Your Rights & Control

* **Access & Deletion:** Because your personal data is stored locally on your PC, you have direct, immediate access to inspect, export, edit, or delete it at any time.
* **License Data Deletion:** If you purchased a license and want your purchase/activation record removed, contact us or our Merchant of Record.
* **Opt-Out:** You can turn off Gemini completely at any time using the master switch in *Privacy* settings (`Off = no AI, no mic, no screen`).

---

## 5. Contact

If you have questions about this Privacy Policy, please reach out via [github.com/Nandan-D14/island-windows](https://github.com/Nandan-D14/island-windows).
