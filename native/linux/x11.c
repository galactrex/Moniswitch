// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

#include <X11/XKBlib.h>
#include <X11/Xlib.h>
#include <X11/extensions/XInput2.h>
#include <linux/input-event-codes.h>
#include <poll.h>
#include <stdio.h>
#include <unistd.h>
#include <xkbcommon/xkbcommon.h>

#include "hold.h"

enum { GRAB_MILLISECONDS = 2500, X11_OFFSET = 8 };

static Cursor invisible_cursor(Display *display, Window window)
{
    static const char empty[] = {0};
    XColor black = {0};
    Pixmap picture = XCreateBitmapFromData(display, window, empty, 1, 1);
    Cursor cursor = XCreatePixmapCursor(display, picture, picture, &black, &black, 0, 0);

    XFreePixmap(display, picture);
    return cursor;
}

// The desktop's own shortcut holds the keyboard until its keys are up, so this can need a few tries.
static bool grab(Display *display, Window root, Cursor cursor)
{
    int64_t until = now() + GRAB_MILLISECONDS;

    do {
        if (XGrabKeyboard(display, root, False, GrabModeAsync, GrabModeAsync, CurrentTime) == GrabSuccess) {
            if (XGrabPointer(display, root, False, ButtonPressMask | ButtonReleaseMask, GrabModeAsync,
                    GrabModeAsync, None, cursor, CurrentTime) == GrabSuccess) {
                return true;
            }
            XUngrabKeyboard(display, CurrentTime);
            XFlush(display);
        }
        usleep(30000);
    } while (now() < until);
    return false;
}

static void on_key(Display *display, XKeyEvent *event)
{
    unsigned int used;
    KeySym symbol = NoSymbol, plain = NoSymbol;
    unsigned int group = XkbGroupForCoreState(event->state);

    XkbLookupKeySym(display, (KeyCode)event->keycode, event->state, &used, &symbol);
    plain = XkbKeycodeToKeysym(display, (KeyCode)event->keycode, (int)group, 0);

    struct key key = {
        .code = event->keycode - X11_OFFSET,
        .symbol = (uint32_t)symbol,
        .character = xkb_keysym_to_utf32((xkb_keysym_t)symbol),
        .plain = (uint32_t)plain,
        .locks = (event->state & LockMask ? LOCK_CAPS : 0) | (event->state & Mod2Mask ? LOCK_NUM : 0),
    };
    say_key(event->type == KeyRelease ? 'u' : is_down(key.code) ? 'r' : 'd', &key);
}

static void on_button(XButtonEvent *event)
{
    bool down = event->type == ButtonPress;

    switch (event->button) {
    case Button1: say_button(BTN_LEFT, down); break;
    case Button2: say_button(BTN_MIDDLE, down); break;
    case Button3: say_button(BTN_RIGHT, down); break;
    case 8: say_button(BTN_SIDE, down); break;
    case 9: say_button(BTN_EXTRA, down); break;
    // X11 calls each notch of the wheel a button.
    case 4: say_wheel(0, down ? NOTCH : 0); break;
    case 5: say_wheel(0, down ? -NOTCH : 0); break;
    case 6: say_wheel(down ? -NOTCH : 0, 0); break;
    case 7: say_wheel(down ? NOTCH : 0, 0); break;
    default: break;
    }
}

static void on_raw_motion(const XIRawEvent *event)
{
    double x = 0, y = 0;
    const double *value = event->valuators.values;

    for (int axis = 0; axis < event->valuators.mask_len * 8 && axis < 2; axis++) {
        if (XIMaskIsSet(event->valuators.mask, axis)) {
            *(axis ? &y : &x) = *value++;
        }
    }
    if (x != 0 || y != 0) {
        say_motion(x, y);
    }
}

int hold_x11(bool only_check)
{
    Display *display = XOpenDisplay(NULL);
    int extension, event_base, error_base, major = 2, minor = 1;

    if (!display) {
        fprintf(stderr, "No desktop was found.\n");
        return HOLD_UNSUPPORTED;
    }
    if (!XQueryExtension(display, "XInputExtension", &extension, &event_base, &error_base)
        || XIQueryVersion(display, &major, &minor) != Success) {
        fprintf(stderr, "This desktop is too old to share its mouse.\n");
        XCloseDisplay(display);
        return HOLD_UNSUPPORTED;
    }
    if (only_check) {
        XCloseDisplay(display);
        return HOLD_OK;
    }

    Window root = DefaultRootWindow(display);
    // Without this a held key looks like one that is pressed again and again.
    XkbSetDetectableAutoRepeat(display, True, NULL);
    if (!grab(display, root, invisible_cursor(display, root))) {
        fprintf(stderr, "Another program holds the keyboard.\n");
        XCloseDisplay(display);
        return HOLD_FAILED;
    }

    // Raw movement goes on when the pointer is already at the edge.
    unsigned char bits[XIMaskLen(XI_RawMotion)] = {0};
    XISetMask(bits, XI_RawMotion);
    XIEventMask mask = {.deviceid = XIAllMasterDevices, .mask_len = sizeof(bits), .mask = bits};
    XISelectEvents(display, root, &mask, 1);
    XSync(display, False);
    say_held();

    struct pollfd watched[] = {
        {.fd = ConnectionNumber(display), .events = POLLIN},
        {.fd = STDIN_FILENO, .events = POLLIN},
    };
    for (;;) {
        while (XPending(display)) {
            XEvent event;
            XNextEvent(display, &event);
            if (event.type == KeyPress || event.type == KeyRelease) {
                on_key(display, &event.xkey);
            } else if (event.type == ButtonPress || event.type == ButtonRelease) {
                on_button(&event.xbutton);
            } else if (event.type == MappingNotify) {
                XRefreshKeyboardMapping(&event.xmapping);
            } else if (event.xcookie.type == GenericEvent && event.xcookie.extension == extension
                && XGetEventData(display, &event.xcookie)) {
                on_raw_motion(event.xcookie.data);
                XFreeEventData(display, &event.xcookie);
            }
        }
        fflush(stdout);
        if (poll(watched, 2, -1) < 0 || watched[1].revents) {
            break;
        }
    }
    XUngrabPointer(display, CurrentTime);
    XUngrabKeyboard(display, CurrentTime);
    XCloseDisplay(display);
    return HOLD_OK;
}
