// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only
//
// Wayland gives keys only to the window in front. This opens an invisible one,
// so it sees nothing that is typed at any other time.

#include <errno.h>
#include <poll.h>
#include <stdio.h>
#include <string.h>
#include <sys/mman.h>
#include <unistd.h>
#include <wayland-client.h>
#include <xkbcommon/xkbcommon.h>

#include "hold.h"
#include "keyboard-shortcuts-inhibit-unstable-v1.h"
#include "pointer-constraints-unstable-v1.h"
#include "relative-pointer-unstable-v1.h"
#include "wlr-layer-shell-unstable-v1.h"

// A screen that switches away can take its window with it. Another one has this long to get the keyboard.
enum { REGAIN_MILLISECONDS = 1500, REOPEN_MILLISECONDS = 300, XKB_OFFSET = 8, LINES_PER_NOTCH = 15, MAX_SCREENS = 16 };

// Every screen gets a window, because the pointer can only be held by the one it is on.
struct window {
    struct wl_output *output; // NULL while this place is free
    uint32_t id;
    struct wl_surface *surface;
    struct zwlr_layer_surface_v1 *layer_surface;
    struct wl_buffer *buffer;
    struct zwp_locked_pointer_v1 *lock;
    struct zwp_keyboard_shortcuts_inhibitor_v1 *inhibitor;
    bool closed;
    int64_t opened_at;
};

static struct {
    struct wl_display *display;
    struct wl_compositor *compositor;
    struct wl_shm *shm;
    struct wl_seat *seat;
    struct wl_keyboard *keyboard;
    struct wl_pointer *pointer;
    struct zwlr_layer_shell_v1 *layer_shell;
    struct zwp_pointer_constraints_v1 *constraints;
    struct zwp_relative_pointer_manager_v1 *relative_manager;
    struct zwp_keyboard_shortcuts_inhibit_manager_v1 *inhibit_manager;

    struct window windows[MAX_SCREENS];
    struct wl_surface *focus; // the window that has the keyboard
    struct zwp_locked_pointer_v1 *locked; // the lock that holds the pointer
    struct zwp_relative_pointer_v1 *relative;
    bool failed, announced;
    int64_t unfocused_at;

    struct xkb_context *xkb;
    struct xkb_keymap *keymap;
    struct xkb_state *state;
    int32_t repeat_rate, repeat_delay;
    struct key repeating;
    int64_t repeat_at; // 0 while nothing repeats
} app;

static void announce(void)
{
    if (!app.announced && app.focus && (app.locked || !app.pointer)) {
        app.announced = true;
        say_held();
    }
}

// Keyboard

static void keyboard_keymap(void *data, struct wl_keyboard *keyboard, uint32_t format, int32_t fd, uint32_t size)
{
    (void)data; (void)keyboard;
    char *text = format == WL_KEYBOARD_KEYMAP_FORMAT_XKB_V1 ? mmap(NULL, size, PROT_READ, MAP_PRIVATE, fd, 0) : MAP_FAILED;
    close(fd);
    if (text == MAP_FAILED) {
        app.failed = true;
        return;
    }
    xkb_state_unref(app.state);
    xkb_keymap_unref(app.keymap);
    app.keymap = xkb_keymap_new_from_string(app.xkb, text, XKB_KEYMAP_FORMAT_TEXT_V1, XKB_KEYMAP_COMPILE_NO_FLAGS);
    app.state = app.keymap ? xkb_state_new(app.keymap) : NULL;
    app.failed |= !app.state;
    munmap(text, size);
}

static void keyboard_enter(void *data, struct wl_keyboard *keyboard, uint32_t serial, struct wl_surface *surface,
    struct wl_array *held)
{
    // Keys in "held" went down before. The other computer never heard of them.
    (void)data; (void)keyboard; (void)serial; (void)held;
    app.focus = surface;
    announce();
}

static void lose_focus(void)
{
    app.focus = NULL;
    app.unfocused_at = now();
    app.repeat_at = 0;
    release_keys();
}

static void keyboard_leave(void *data, struct wl_keyboard *keyboard, uint32_t serial, struct wl_surface *surface)
{
    (void)data; (void)keyboard; (void)serial; (void)surface;
    lose_focus();
}

static void keyboard_key(void *data, struct wl_keyboard *keyboard, uint32_t serial, uint32_t time, uint32_t code,
    uint32_t state)
{
    (void)data; (void)keyboard; (void)serial; (void)time;
    if (!app.state) {
        return;
    }
    xkb_keycode_t keycode = code + XKB_OFFSET;
    const xkb_keysym_t *plain;
    xkb_layout_index_t layout = xkb_state_key_get_layout(app.state, keycode);
    int count = xkb_keymap_key_get_syms_by_level(app.keymap, keycode, layout, 0, &plain);
    struct key key = {
        .code = code,
        .symbol = xkb_state_key_get_one_sym(app.state, keycode),
        .plain = count > 0 ? plain[0] : 0,
        .locks = (xkb_state_mod_name_is_active(app.state, XKB_MOD_NAME_CAPS, XKB_STATE_MODS_LOCKED) > 0 ? LOCK_CAPS : 0)
            | (xkb_state_mod_name_is_active(app.state, XKB_MOD_NAME_NUM, XKB_STATE_MODS_LOCKED) > 0 ? LOCK_NUM : 0),
    };
    // Not from the state, which turns Ctrl and a letter into a control code.
    key.character = xkb_keysym_to_utf32(key.symbol);

    bool down = state == WL_KEYBOARD_KEY_STATE_PRESSED;
    say_key(down ? 'd' : 'u', &key);
    if (down && app.repeat_rate > 0 && xkb_keymap_key_repeats(app.keymap, keycode)) {
        app.repeating = key;
        app.repeat_at = now() + app.repeat_delay;
    } else if (!down && code == app.repeating.code) {
        app.repeat_at = 0;
    }
}

static void keyboard_modifiers(void *data, struct wl_keyboard *keyboard, uint32_t serial, uint32_t depressed,
    uint32_t latched, uint32_t locked, uint32_t group)
{
    (void)data; (void)keyboard; (void)serial;
    if (app.state) {
        xkb_state_update_mask(app.state, depressed, latched, locked, 0, 0, group);
    }
}

static void keyboard_repeat(void *data, struct wl_keyboard *keyboard, int32_t rate, int32_t delay)
{
    (void)data; (void)keyboard;
    app.repeat_rate = rate;
    app.repeat_delay = delay;
}

static const struct wl_keyboard_listener keyboard_listener = {
    .keymap = keyboard_keymap,
    .enter = keyboard_enter,
    .leave = keyboard_leave,
    .key = keyboard_key,
    .modifiers = keyboard_modifiers,
    .repeat_info = keyboard_repeat,
};

// Mouse

static void pointer_enter(void *data, struct wl_pointer *pointer, uint32_t serial, struct wl_surface *surface,
    wl_fixed_t x, wl_fixed_t y)
{
    (void)data; (void)surface; (void)x; (void)y;
    wl_pointer_set_cursor(pointer, serial, NULL, 0, 0);
}

static void pointer_leave(void *data, struct wl_pointer *pointer, uint32_t serial, struct wl_surface *surface)
{
    (void)data; (void)pointer; (void)serial; (void)surface;
}

static void pointer_motion(void *data, struct wl_pointer *pointer, uint32_t time, wl_fixed_t x, wl_fixed_t y)
{
    (void)data; (void)pointer; (void)time; (void)x; (void)y;
}

static void pointer_button(void *data, struct wl_pointer *pointer, uint32_t serial, uint32_t time, uint32_t button,
    uint32_t state)
{
    (void)data; (void)pointer; (void)serial; (void)time;
    say_button(button, state == WL_POINTER_BUTTON_STATE_PRESSED);
}

static void pointer_axis(void *data, struct wl_pointer *pointer, uint32_t time, uint32_t axis, wl_fixed_t value)
{
    (void)data; (void)pointer; (void)time;
    double turned = wl_fixed_to_double(value) * NOTCH / LINES_PER_NOTCH;
    if (axis == WL_POINTER_AXIS_VERTICAL_SCROLL) {
        say_wheel(0, -turned);
    } else {
        say_wheel(turned, 0);
    }
}

// The seat is bound at version 4, so later pointer events never arrive.
static const struct wl_pointer_listener pointer_listener = {
    .enter = pointer_enter,
    .leave = pointer_leave,
    .motion = pointer_motion,
    .button = pointer_button,
    .axis = pointer_axis,
};

static void relative_motion(void *data, struct zwp_relative_pointer_v1 *relative, uint32_t time_high, uint32_t time_low,
    wl_fixed_t x, wl_fixed_t y, wl_fixed_t raw_x, wl_fixed_t raw_y)
{
    (void)data; (void)relative; (void)time_high; (void)time_low; (void)raw_x; (void)raw_y;
    if (app.announced) {
        say_motion(wl_fixed_to_double(x), wl_fixed_to_double(y));
    }
}

static const struct zwp_relative_pointer_v1_listener relative_listener = {.relative_motion = relative_motion};

static void lock_locked(void *data, struct zwp_locked_pointer_v1 *lock)
{
    (void)data;
    app.locked = lock;
    announce();
}

static void lock_unlocked(void *data, struct zwp_locked_pointer_v1 *lock)
{
    (void)data;
    if (app.locked == lock) {
        app.locked = NULL;
    }
}

static const struct zwp_locked_pointer_v1_listener lock_listener = {.locked = lock_locked, .unlocked = lock_unlocked};

static void seat_capabilities(void *data, struct wl_seat *seat, uint32_t capabilities)
{
    (void)data;
    if ((capabilities & WL_SEAT_CAPABILITY_KEYBOARD) && !app.keyboard) {
        app.keyboard = wl_seat_get_keyboard(seat);
        wl_keyboard_add_listener(app.keyboard, &keyboard_listener, NULL);
    }
    if ((capabilities & WL_SEAT_CAPABILITY_POINTER) && !app.pointer) {
        app.pointer = wl_seat_get_pointer(seat);
        wl_pointer_add_listener(app.pointer, &pointer_listener, NULL);
    }
}

static void seat_name(void *data, struct wl_seat *seat, const char *name)
{
    (void)data; (void)seat; (void)name;
}

static const struct wl_seat_listener seat_listener = {.capabilities = seat_capabilities, .name = seat_name};

// Window

static struct wl_buffer *transparent_buffer(uint32_t width, uint32_t height)
{
    // A layer surface can be told any size, so refuse sizes that would overflow the 32-bit pool.
    if (width == 0 || height == 0 || width > 16384 || height > 16384) {
        return NULL;
    }
    int32_t stride = (int32_t)width * 4;
    int32_t size = stride * (int32_t)height;
    int fd = memfd_create("moniswitch-hold", MFD_CLOEXEC);
    if (fd < 0) {
        return NULL;
    }
    if (ftruncate(fd, size) < 0) {
        close(fd);
        return NULL;
    }
    struct wl_shm_pool *pool = wl_shm_create_pool(app.shm, fd, size);
    struct wl_buffer *buffer = wl_shm_pool_create_buffer(
        pool, 0, (int32_t)width, (int32_t)height, stride, WL_SHM_FORMAT_ARGB8888);
    wl_shm_pool_destroy(pool);
    close(fd);
    return buffer;
}

static void layer_configure(void *data, struct zwlr_layer_surface_v1 *layer_surface, uint32_t serial, uint32_t width,
    uint32_t height)
{
    struct window *window = data;

    zwlr_layer_surface_v1_ack_configure(layer_surface, serial);
    struct wl_buffer *buffer = transparent_buffer(width, height);
    if (!buffer) {
        app.failed = true;
        return;
    }
    wl_surface_attach(window->surface, buffer, 0, 0);
    wl_surface_damage_buffer(window->surface, 0, 0, INT32_MAX, INT32_MAX);
    wl_surface_commit(window->surface);
    if (window->buffer) {
        wl_buffer_destroy(window->buffer);
    }
    window->buffer = buffer;
}

static void layer_closed(void *data, struct zwlr_layer_surface_v1 *layer_surface)
{
    struct window *window = data;

    (void)layer_surface;
    window->closed = true;
}

static const struct zwlr_layer_surface_v1_listener layer_listener = {
    .configure = layer_configure,
    .closed = layer_closed,
};

static void lock_pointer(struct window *window)
{
    window->lock = zwp_pointer_constraints_v1_lock_pointer(app.constraints, window->surface, app.pointer, NULL,
        ZWP_POINTER_CONSTRAINTS_V1_LIFETIME_PERSISTENT);
    zwp_locked_pointer_v1_add_listener(window->lock, &lock_listener, NULL);
    if (!app.relative) {
        app.relative = zwp_relative_pointer_manager_v1_get_relative_pointer(app.relative_manager, app.pointer);
        zwp_relative_pointer_v1_add_listener(app.relative, &relative_listener, NULL);
    }
}

static void open_window(struct window *window)
{
    window->opened_at = now();
    window->surface = wl_compositor_create_surface(app.compositor);
    window->layer_surface = zwlr_layer_shell_v1_get_layer_surface(
        app.layer_shell, window->surface, window->output, ZWLR_LAYER_SHELL_V1_LAYER_OVERLAY, "moniswitch-hold");
    zwlr_layer_surface_v1_add_listener(window->layer_surface, &layer_listener, window);
    zwlr_layer_surface_v1_set_anchor(window->layer_surface,
        ZWLR_LAYER_SURFACE_V1_ANCHOR_TOP | ZWLR_LAYER_SURFACE_V1_ANCHOR_BOTTOM
            | ZWLR_LAYER_SURFACE_V1_ANCHOR_LEFT | ZWLR_LAYER_SURFACE_V1_ANCHOR_RIGHT);
    zwlr_layer_surface_v1_set_exclusive_zone(window->layer_surface, -1);
    // All of them ask for the keyboard, so that one still has it after a screen goes away.
    zwlr_layer_surface_v1_set_keyboard_interactivity(
        window->layer_surface, ZWLR_LAYER_SURFACE_V1_KEYBOARD_INTERACTIVITY_EXCLUSIVE);
    window->inhibitor = zwp_keyboard_shortcuts_inhibit_manager_v1_inhibit_shortcuts(
        app.inhibit_manager, window->surface, app.seat);
    if (app.pointer) {
        lock_pointer(window);
    }
    wl_surface_commit(window->surface);
}

static void close_window(struct window *window)
{
    if (!window->surface) {
        return;
    }
    if (window->lock) {
        if (app.locked == window->lock) {
            app.locked = NULL;
        }
        zwp_locked_pointer_v1_destroy(window->lock);
        window->lock = NULL;
    }
    zwp_keyboard_shortcuts_inhibitor_v1_destroy(window->inhibitor);
    zwlr_layer_surface_v1_destroy(window->layer_surface);
    if (app.focus == window->surface) {
        // The desktop does not always say so for a window that is gone.
        lose_focus();
    }
    wl_surface_destroy(window->surface);
    if (window->buffer) {
        wl_buffer_destroy(window->buffer);
    }
    window->inhibitor = NULL;
    window->layer_surface = NULL;
    window->surface = NULL;
    window->buffer = NULL;
    window->closed = false;
}

static void tend_windows(void)
{
    for (struct window *window = app.windows; window < app.windows + MAX_SCREENS; window++) {
        if (window->closed) {
            close_window(window);
        }
        // A desktop may close a new window at once while its screen is going away.
        if (window->output && !window->surface && now() - window->opened_at > REOPEN_MILLISECONDS) {
            open_window(window);
        }
        // A mouse that was plugged in later.
        if (window->surface && app.pointer && !window->lock) {
            lock_pointer(window);
        }
    }
}

// Desktop features

static void registry_global(void *data, struct wl_registry *registry, uint32_t id, const char *interface,
    uint32_t version)
{
    (void)data;
    if (!strcmp(interface, wl_compositor_interface.name) && version >= 4) {
        app.compositor = wl_registry_bind(registry, id, &wl_compositor_interface, 4);
    } else if (!strcmp(interface, wl_shm_interface.name)) {
        app.shm = wl_registry_bind(registry, id, &wl_shm_interface, 1);
    } else if (!strcmp(interface, wl_seat_interface.name) && version >= 4 && !app.seat) {
        app.seat = wl_registry_bind(registry, id, &wl_seat_interface, 4);
        wl_seat_add_listener(app.seat, &seat_listener, NULL);
    } else if (!strcmp(interface, wl_output_interface.name)) {
        for (struct window *window = app.windows; window < app.windows + MAX_SCREENS; window++) {
            if (!window->output) {
                window->output = wl_registry_bind(registry, id, &wl_output_interface, 1);
                window->id = id;
                window->opened_at = 0;
                break;
            }
        }
    } else if (!strcmp(interface, zwlr_layer_shell_v1_interface.name)) {
        app.layer_shell = wl_registry_bind(registry, id, &zwlr_layer_shell_v1_interface, 1);
    } else if (!strcmp(interface, zwp_pointer_constraints_v1_interface.name)) {
        app.constraints = wl_registry_bind(registry, id, &zwp_pointer_constraints_v1_interface, 1);
    } else if (!strcmp(interface, zwp_relative_pointer_manager_v1_interface.name)) {
        app.relative_manager = wl_registry_bind(registry, id, &zwp_relative_pointer_manager_v1_interface, 1);
    } else if (!strcmp(interface, zwp_keyboard_shortcuts_inhibit_manager_v1_interface.name)) {
        app.inhibit_manager = wl_registry_bind(
            registry, id, &zwp_keyboard_shortcuts_inhibit_manager_v1_interface, 1);
    }
}

static void registry_remove(void *data, struct wl_registry *registry, uint32_t id)
{
    (void)data; (void)registry;
    for (struct window *window = app.windows; window < app.windows + MAX_SCREENS; window++) {
        if (window->output && window->id == id) {
            close_window(window);
            wl_output_destroy(window->output);
            window->output = NULL;
        }
    }
}

static const struct wl_registry_listener registry_listener = {
    .global = registry_global,
    .global_remove = registry_remove,
};

static int wait_time(void)
{
    int64_t next = app.repeat_at ? app.repeat_at : now() + 1000;

    if (!app.focus) {
        next = now() + 50;
    }
    int64_t left = next - now();
    return left < 0 ? 0 : (int)left;
}

static int run(void)
{
    struct pollfd watched[] = {
        {.fd = wl_display_get_fd(app.display), .events = POLLIN},
        {.fd = STDIN_FILENO, .events = POLLIN},
    };

    app.unfocused_at = now();
    for (;;) {
        tend_windows();
        while (wl_display_prepare_read(app.display) != 0) {
            if (wl_display_dispatch_pending(app.display) < 0) {
                return HOLD_LOST;
            }
        }
        fflush(stdout);
        if (wl_display_flush(app.display) < 0 && errno != EAGAIN) {
            wl_display_cancel_read(app.display);
            return HOLD_LOST;
        }
        if (poll(watched, 2, wait_time()) < 0 && errno != EINTR) {
            wl_display_cancel_read(app.display);
            return HOLD_FAILED;
        }
        if (watched[0].revents) {
            if (wl_display_read_events(app.display) < 0) {
                return HOLD_LOST;
            }
        } else {
            wl_display_cancel_read(app.display);
        }
        if (wl_display_dispatch_pending(app.display) < 0 || app.failed) {
            return HOLD_LOST;
        }
        if (watched[1].revents) {
            return HOLD_OK;
        }
        if (!app.focus && now() - app.unfocused_at > REGAIN_MILLISECONDS) {
            return HOLD_LOST;
        }
        if (app.repeat_at && now() >= app.repeat_at) {
            say_key('r', &app.repeating);
            app.repeat_at = now() + 1000 / app.repeat_rate;
        }
    }
}

int hold_wayland(bool only_check)
{
    app.display = wl_display_connect(NULL);
    app.xkb = xkb_context_new(XKB_CONTEXT_NO_FLAGS);
    if (!app.display || !app.xkb) {
        fprintf(stderr, "No desktop was found.\n");
        return HOLD_UNSUPPORTED;
    }
    wl_registry_add_listener(wl_display_get_registry(app.display), &registry_listener, NULL);
    // Twice: once for the list of features, once for the details of the seat.
    if (wl_display_roundtrip(app.display) < 0 || wl_display_roundtrip(app.display) < 0) {
        return HOLD_FAILED;
    }
    if (!app.compositor || !app.shm || !app.seat || !app.layer_shell || !app.constraints || !app.relative_manager
        || !app.inhibit_manager) {
        fprintf(stderr, "This desktop does not let Moniswitch hold the keyboard. Hyprland, Sway, KDE and X11 do.\n");
        return HOLD_UNSUPPORTED;
    }

    int result = only_check ? HOLD_OK : run();
    for (struct window *window = app.windows; window < app.windows + MAX_SCREENS; window++) {
        close_window(window);
    }
    wl_display_flush(app.display);
    wl_display_disconnect(app.display);
    return result;
}
