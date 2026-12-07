#include "aeginext_modifier_input.h"

#import <AppKit/AppKit.h>
#import <Carbon/Carbon.h>
#include <IOKit/hidsystem/IOLLEvent.h>
#include <cstdio>

@interface AegiNextModifierMonitor : NSObject
@property(nonatomic, strong) id eventMonitor;
@property(nonatomic, strong) NSMutableArray *trackingObservers;
- (void)stop;
@end

@implementation AegiNextModifierMonitor
- (void)stop
{
    if (self.eventMonitor)
    {
        [NSEvent removeMonitor:self.eventMonitor];
    }
    for (id observer in self.trackingObservers)
    {
        [NSNotificationCenter.defaultCenter removeObserver:observer];
    }
}
@end

namespace
{
struct ModifierKey
{
    uint8_t usage;
    NSEventModifierFlags flag;
};

ModifierKey GetModifierKey(unsigned short keyCode)
{
    switch (keyCode)
    {
        case kVK_Control:      return {0xe0, NX_DEVICELCTLKEYMASK};
        case kVK_Shift:        return {0xe1, NX_DEVICELSHIFTKEYMASK};
        case kVK_Option:       return {0xe2, NX_DEVICELALTKEYMASK};
        case kVK_Command:      return {0xe3, NX_DEVICELCMDKEYMASK};
        case kVK_RightControl: return {0xe4, NX_DEVICERCTLKEYMASK};
        case kVK_RightShift:   return {0xe5, NX_DEVICERSHIFTKEYMASK};
        case kVK_RightOption:  return {0xe6, NX_DEVICERALTKEYMASK};
        case kVK_RightCommand: return {0xe7, NX_DEVICERCMDKEYMASK};
        default:               return {};
    }
}
}

void *an_macos_modifier_monitor_start(an_modifier_transition_callback callback)
{
    if (!callback || !NSThread.isMainThread)
    {
        return nullptr;
    }

    auto monitor = [[AegiNextModifierMonitor alloc] init];
    @try
    {
        monitor.eventMonitor = [NSEvent addLocalMonitorForEventsMatchingMask:NSEventMaskFlagsChanged handler:^NSEvent *(NSEvent *event)
        {
            auto key = GetModifierKey(event.keyCode);
            NSWindow *window = event.window;
            if (!window)
            {
                window = NSApp.keyWindow;
            }
            if (key.usage && NSApp.isActive && window.isKeyWindow)
            {
                callback((__bridge void *)window, key.usage, (event.modifierFlags & key.flag) != 0);
            }
            return event;
        }];

        if (!monitor.eventMonitor)
        {
            return nullptr;
        }

        // AppKit can consume flagsChanged events inside nested menu and window tracking loops.
        monitor.trackingObservers = [NSMutableArray array];
        for (NSNotificationName notification in @[NSMenuDidBeginTrackingNotification, NSWindowWillMoveNotification,
            NSWindowWillStartLiveResizeNotification])
        {
            id observer = [NSNotificationCenter.defaultCenter addObserverForName:notification object:nil queue:nil
                usingBlock:^(NSNotification *event)
                {
                    NSWindow *window = [event.object isKindOfClass:NSWindow.class] ? event.object : NSApp.keyWindow;
                    if (NSThread.isMainThread && window)
                    {
                        callback((__bridge void *)window, 0, 0);
                    }
                }];
            [monitor.trackingObservers addObject:observer];
        }
        return (__bridge_retained void *)monitor;
    }
    @catch (NSException *exception)
    {
        [monitor stop];
        std::fprintf(stderr, "AegiNext: could not install the modifier event monitor: %s\n", exception.reason.UTF8String);
        return nullptr;
    }
}

void an_macos_modifier_monitor_stop(void *monitor)
{
    if (!monitor)
    {
        return;
    }

    @try
    {
        AegiNextModifierMonitor *instance = (__bridge_transfer AegiNextModifierMonitor *)monitor;
        [instance stop];
    }
    @catch (NSException *exception)
    {
        std::fprintf(stderr, "AegiNext: could not remove the modifier event monitor: %s\n", exception.reason.UTF8String);
    }
}
