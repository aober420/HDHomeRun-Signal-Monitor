<p align="center"><img src="assets/banner.png" alt="HDHomeRun Signal Monitor" width="100%"></p>

# HDHomeRun Signal Monitor

Live antenna reception readings inside Jellyfin 12.x (12.2 or later). Watch each tuner's channel, signal strength, signal quality, and symbol quality update automatically, with a rolling graph to help adjust your antenna.

## Installation

Add this repository URL under **Dashboard → Plugins → Repositories**:

```text
https://raw.githubusercontent.com/aober420/HDHomeRun-Signal-Monitor/main/manifest.json
```

Install **HDHomeRun Signal Monitor** and restart Jellyfin. Open **HDHomeRun Signal Monitor** from the dashboard sidebar under **Plugins** (antenna icon), or from its plugin settings. Play a channel or start a channel scan on your HDHomeRun to see its reception. During a scan, the monitor also shows progress, channels found, and the current frequency when supplied by your tuner. Idle tuners have no signal readings.

The monitor uses HDHomeRun tuners already configured under Live TV. Additional addresses can be entered on its settings page. It reads status only and does not change channels. No account or subscription is required.

Supports Jellyfin 12.2 and later compatible releases in the 12.x series. Live signal readings pause when the browser tab is hidden or you leave the **Tuners** tab.

## Firmware

The **Firmware** tab lists the installed version for each configured HDHomeRun. If a device offers an update, the tab shows the new version, SiliconDust’s patch notes when available, and a link to the device’s own update page.

Jellyfin checks for firmware at startup and every two hours. You can change the interval in **Dashboard → Scheduled Tasks → Check HDHomeRun firmware**. With [JavaScript Injector](https://github.com/n00bcodr/Jellyfin-JavaScript-Injector) installed, a firmware update shows administrators a **Tuner Firmware** shortcut in the Jellyfin web profile menu and a green dot on their avatar. The **Firmware** tab in Signal Monitor is available for manual checks at any time.

## License

Copyright (c) 2026 aober420 (Aober). Plugin source is licensed under **GPL-3.0-only**. See [LICENSE](LICENSE) and [NOTICE](NOTICE). Third-party components retain their respective licenses.
