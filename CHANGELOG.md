# Changelog

## 1.3.0

- Touchpad mode: only the pen buttons click now, so moving around never does. Setup asks which you prefer, and "Tap to click" under Pointer brings taps back. Pens without buttons still tap
- Hold pen button 2 and slide to scroll. A short press still right-clicks
- Pressing a button no longer nudges the cursor off its target, and neither does lifting the pen
- The cursor follows small movements straight away
- Handwriting: with "Type what I write" on, write a word on the tablet while you're in a text box and it's typed. A pop-up shows your strokes and the word as you go. Or choose Write under Modes. Windows reads it on your PC
- It reads joined-up writing too. Press the clicking pen button twice after a word to delete it. "Write instead of the keyboard" makes the keyboard's button start writing
- Edge trainer: learn where the tablet ends without looking. There's an optional beep near the edge too, off by default
- The cursor follows the pen much more closely while it slides
- The panel shows the pen live: where it is, how hard it presses and how often the tablet reports. Pages slide when you move between them
- Drags hold steadier at the start, and you can lift the pen and carry on while holding the button

## 1.2.1

- Setup no longer force-closes a running copy, and no longer packs its contents in a way antivirus software can't look into. Some had mistaken 1.2.0 for something harmful
- Updates show a small progress window instead of installing unseen
- An update that an antivirus blocks is given up on cleanly, and Penchant says so

## 1.2.0

Touchpad mode, reworked from recordings of a real pen:

- Taps that slip a few millimetres now click, right where they began. Before, most quick taps counted as movement
- Clicks go through the moment you lift, instead of a fifth of a second later
- Many pens drop out for a moment when one of their buttons is pressed. That no longer drops clicks or drags, makes the cursor jump, or sets off the "choppy signal" notice
- Finer control when moving slowly, and no lost distance at the start of a slide
- Opening the keyboard no longer switches touchpad mode off. The old way is still there, as "The tablet is the keyboard"
- Pressing pen button 1 twice is a double-click again. Pen button 2 twice opens the keyboard

New, under Experiments:

- Pen gestures: tap hard or touch and hold to right-click, press hard to grab, zoom along the left edge, scroll sideways along the top, volume along the bottom, scrolling that glides, and actions for the four corners. Starts with a one-minute setup that measures your pressure, for each tablet
- Game mode for 3D games: matches your in-game sensitivity, stops dead when you lift, can shoot when you squeeze, and becomes a touchpad in menus. Has its own setup
- 3D aim trainer with flick, tracking, switching, peek and edit drills, which can also find your best sensitivity

## 1.1.0

- Touchpad mode, now the standard way to move: the cursor follows only while the pen touches, taps click, two taps double-click, and tap-then-slide drags. Scroll along the right edge. Turn it off on the first page, or under Modes in the circle menu
- On-screen keyboard made for the pen: while it is open, the tablet is the keyboard. Press a pen button twice to open it
- Read selected text aloud, word by word, with the voices in Windows
- Any button can do something else when pressed twice
- Circle menu: a Modes ring with every profile, and choices that do more than shortcuts
- Setup asks how the pen should move, measures double-taps, and ends with basic and recommended settings side by side to try
- Fixed: double-clicks with a hovering pen could land on two different spots
- Fixed: high click steadiness made the cursor stick while the pen was pressed

## 1.0.0

First public release.

- Mouse-style and tablet-style movement, with smoothing and click steadiness
- Guided setup that measures speed, shake and tap pressure
- Profiles that can follow the app in front
- Button mapping with a second layer, and a circle menu
- Edge hint, connection notices, and warnings for administrator apps, choppy signals and conflicting drivers
- Tablet check
- Automatic updates
