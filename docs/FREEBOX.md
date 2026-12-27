# Internet box: Freebox

The **Internet box** widget shows your internet provider's box. For now it reads one kind: the Freebox of the French provider
[Free](https://www.free.fr), through Freebox OS's own API ([dev.freebox.fr](https://dev.freebox.fr/sdk/os/)). It only
reads: it changes no setting, never restarts the box and never starts a Wi-Fi scan (a scan cuts the Wi-Fi for a moment).

The widget's **Show** option picks the view; add the widget several times to see several.

| View | What it shows |
|---|---|
| **Overview** | The connection, the live download and upload with the last minutes as a line, the devices online, how long the box has been up and its hottest temperature |
| **Connection** | The rates against the line's own speed, the data exchanged since the connection started, the fibre's light, and with **Show the public IP addresses** (off by default) the IPv4 and IPv6 addresses |
| **Connected devices** | Each device with its rate, its Wi-Fi signal, link speed, data used and time connected, the busiest first; **Also list devices that left** adds the others with when they were last seen |
| **Ethernet ports** | Each port's link speed, rate, errors and the devices behind it |
| **Wi-Fi** | Each band's own networks, channel, how busy the channels are, and how many networks are nearby, as the box last saw them; **Show the names of nearby networks** (off by default) lists the strongest ones |
| **System** | The model, firmware, uptime, temperatures and fans |
| **History** | The internet traffic, the Ethernet ports or the temperatures over the last hour, 24 hours or 7 days, from the box's own record |

## Connect it

1. The computer must be on the Freebox's network, with the Freebox as its router.
2. In **Settings › Connections › Internet box**, turn on **Read a Freebox** and press **Connect the Freebox**.
3. The Freebox asks on its own front whether to accept **PhoneBox**: accept it there. There is no password to type.
   If Settings says that applications are blocked, Freebox OS refuses new requests: allow them in **Gestion des accès**,
   connect, then turn that off again if you like. The access already granted keeps working.
4. Save, and add the **Internet box** widget to a page.

## Which rights it has

The Freebox gives every new application a set of rights by itself; PhoneBox cannot ask for fewer. On a Freebox v8 it gave
the files, the downloads, the contacts, the call log, the recordings, the TV and the virtual machines. It did not give
**changing the Freebox's settings**.

PhoneBox uses none of them: reading the connection, the devices and the system is always allowed. So untick them all for
PhoneBox in **Freebox OS › Gestion des accès › Applications**; the widget works the same.

The access is kept in `freebox-token.json` next to your settings, readable by your user only. It is never shown, never sent
to the phone, and never sent to the box itself (the box gets a proof computed from it). **Forget this Freebox** in Settings
only makes this computer forget it; to withdraw it, remove PhoneBox in **Freebox OS › Gestion des accès › Applications**.

## Where it connects

Only to the local address of the computer's router, over HTTPS. The name every Freebox answers to, `mafreebox.freebox.fr`,
leads to a public address of Free (`212.27.38.253`) that a Freebox answers in Free's place, and that is on the internet from
any other network. PhoneBox therefore never looks that name up. It only checks that the router proves to be a Freebox: its
certificate must carry that name and be signed by one of the authorities Free publishes. Any other router gets no request.

## Limits

- A Freebox in bridge mode, or behind a router of your own, is not the computer's router, so it is not found.
- The rate of a device comes from the Freebox's Wi-Fi or its repeater. A wired device shows its port's rate, so only when it
  is alone on that port.
- What a box has depends on its model: a part it does not have is left out.
- Free marks the history as unstable in its API, so it may change with a firmware update.
