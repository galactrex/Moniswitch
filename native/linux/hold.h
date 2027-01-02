// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only
//
// Shared by both ways of holding the keyboard and mouse.

#ifndef MONISWITCH_HOLD_H
#define MONISWITCH_HOLD_H

#include <stdbool.h>
#include <stdint.h>

enum { HOLD_OK = 0, HOLD_FAILED = 1, HOLD_UNSUPPORTED = 3, HOLD_LOST = 5 };
enum { LOCK_CAPS = 0x1000, LOCK_NUM = 0x2000 };
enum { NOTCH = 120, MAX_CODE = 768 };

struct key {
    uint32_t code;      // as Linux numbers it
    uint32_t symbol;    // what it means now
    uint32_t character; // what it types, or 0
    uint32_t plain;     // what it means without Shift
    uint32_t locks;
};

// Every line goes to the pipe of the program that started this one, and nowhere else.
void say_held(void);
void say_key(char move, const struct key *key);
void say_motion(double x, double y);
void say_button(uint32_t linux_button, bool down);
void say_wheel(double x, double y);

// Lets go of everything said to be down.
void release_keys(void);
bool is_down(uint32_t code);

// Milliseconds that only go forward.
int64_t now(void);

// Each returns one of the codes above. They end when the pipe to stdin closes.
int hold_wayland(bool only_check);
int hold_x11(bool only_check);

#endif
