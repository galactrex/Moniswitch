// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only
//
// Holds the keyboard and mouse while another computer has them, and tells
// Moniswitch what they do. Moniswitch starts it for that time only. When it
// ends, for whatever reason, the desktop has the keyboard again.

#include <linux/input-event-codes.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/prctl.h>
#include <time.h>

#include "hold.h"

static struct key down[MAX_CODE];
static bool pressed[MAX_CODE];
static double wheel_x, wheel_y;

int64_t now(void)
{
    struct timespec time;

    clock_gettime(CLOCK_MONOTONIC, &time);
    return (int64_t)time.tv_sec * 1000 + time.tv_nsec / 1000000;
}

void say_held(void)
{
    puts("held");
    fflush(stdout);
}

bool is_down(uint32_t code)
{
    return code < MAX_CODE && pressed[code];
}

void say_key(char move, const struct key *key)
{
    if (key->code >= MAX_CODE) {
        return;
    }
    pressed[key->code] = move != 'u';
    down[key->code] = *key;
    printf("k %c %u %u %u %u %u\n", move, key->code, key->symbol, key->character, key->plain, key->locks);
}

void release_keys(void)
{
    for (uint32_t code = 0; code < MAX_CODE; code++) {
        if (pressed[code]) {
            say_key('u', &down[code]);
        }
    }
    fflush(stdout);
}

void say_motion(double x, double y)
{
    // Whole thousandths, because a decimal point would depend on the language.
    printf("m %ld %ld\n", lround(x * 1000), lround(y * 1000));
}

void say_button(uint32_t linux_button, bool is_pressed)
{
    int button = linux_button == BTN_LEFT ? 1
        : linux_button == BTN_MIDDLE ? 2
        : linux_button == BTN_RIGHT ? 3
        : linux_button == BTN_SIDE || linux_button == BTN_BACK ? 4
        : linux_button == BTN_EXTRA || linux_button == BTN_FORWARD ? 5
        : 0;

    if (button) {
        printf("b %d %d\n", button, is_pressed);
    }
}

void say_wheel(double x, double y)
{
    wheel_x += x;
    wheel_y += y;
    int whole_x = (int)wheel_x, whole_y = (int)wheel_y;
    if (whole_x || whole_y) {
        wheel_x -= whole_x;
        wheel_y -= whole_y;
        printf("w %d %d\n", whole_x, whole_y);
    }
}

int main(int argc, char **argv)
{
    bool only_check = argc == 2 && !strcmp(argv[1], "--check");

    if (argc > 1 && !only_check) {
        fprintf(stderr, "Moniswitch starts this program itself.\n");
        return 2;
    }
    // No memory dumps: they could hold what someone typed.
    prctl(PR_SET_DUMPABLE, 0);

    const char *wayland = getenv("WAYLAND_DISPLAY");
    const char *session = getenv("XDG_SESSION_TYPE");
    // Under Wayland the X11 way would only see the windows of old programs.
    int result = (wayland && *wayland) || (session && !strcmp(session, "wayland"))
        ? hold_wayland(only_check) : hold_x11(only_check);
    if (!only_check) {
        release_keys();
        puts("lost");
    }
    fflush(stdout);
    return result;
}
