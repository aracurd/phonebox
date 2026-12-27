'use strict';
// Context for translators: what a text that can be read two ways means where the interface shows it. Read by
// Settings › System › Translations (settings.html), which shows a note under its text; the panel never loads it.
// Keyed by entry, as the corrections are saved: dictionary keys as they are, catalog and panel entries as "tc:" and "tp:"
// followed by their English text, so tc:Clock (the widget) and tp:Clock (a frequency) each have their own. In English,
// optional, one per entry: add one when a text has more than one meaning or needs to know what it describes.
// translations.spec.js checks that each note still names a text of the interface.
window.PhoneBoxTranslationNotes = Object.freeze({
  'panel.graphics': 'The button that picks how this phone draws the panel (its graphics mode), followed by the mode. Not the graphics card.',
  's.cd.notConnected': 'The Spotify account, in Settings: PhoneBox is not connected to it yet.',
  's.conn.wifiState.off': 'A phone remembered for wireless debugging, in Settings: the computer is not connected to it at the moment.',
  'tc:Clock': 'The name of the Clock widget in the widget list: a clock that shows the time and the date.',
  'tp:Clear': 'A button on the Notifications and Clipboard widgets: it empties the list. Not the weather.',
  'tp:Clock': 'A column heading in the processor widget\'s list of cores: the clock speed (frequency) of each core. Not a clock.',
  'tp:Graphics': 'The graphics card (GPU): the name of its reading on the computer widgets, as Processor is the CPU\'s.',
  'tp:Mute': 'A button in the sound mixer: an action, it mutes this sound. Unmute is the other one.',
  'tp:Open': 'A state, not an action: a door, window or garage door from Home Assistant that is open.',
  'w.mute': 'An action on a mute button, read out by screen readers before what it mutes. Whether the sound is muted is said apart.',
  'w.notConnected': 'Shown instead of the level of a sound device that is not connected, in the Control Deck mixer.',
  'w.octoprint.disconnected': 'The state of the 3D printer: OctoPrint is not connected to it.',
  'wx.clear': 'A weather condition: a clear sky, without clouds. Not the button that empties a list.',
});
