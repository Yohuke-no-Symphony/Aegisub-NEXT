#ifndef AEGINEXT_MODIFIER_INPUT_H
#define AEGINEXT_MODIFIER_INPUT_H

#include <stdint.h>

#ifdef __cplusplus
extern "C"
{
#endif

/* The key is a USB HID keyboard usage ID, or zero when native event tracking
 * interrupts key delivery. The callback borrows the NSWindow until it returns. */
typedef void (*an_modifier_transition_callback)(void *window, uint8_t key, uint8_t pressed);

/* Install and remove on the AppKit main thread. Removal invalidates the token. */
__attribute__((visibility("default"))) void *an_macos_modifier_monitor_start(an_modifier_transition_callback callback);
__attribute__((visibility("default"))) void an_macos_modifier_monitor_stop(void *monitor);

#ifdef __cplusplus
}
#endif

#endif
