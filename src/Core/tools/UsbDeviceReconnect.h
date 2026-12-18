#pragma once

#include <string_view>
#include <cstdint>

// Cycles only the hub port currently occupied by the exact selected iPhone.
// All phone/stream handles must have been released before calling this.
// 0: request accepted; 44: Windows requires administrator access.
int reconnect_selected_apple_usb(std::string_view serial,
    std::uint64_t deadline = 0);

// Asks PnP to re-enumerate the exact selected iPhone's composite parent
// (CM_Reenumerate_DevNode) so Windows rebuilds the child interface nodes
// and pipe table for the currently active (QuickTime) configuration.
// Requires administrator rights. 0: done and parent started again;
// 44: not elevated; 48: CM_Reenumerate_DevNode failed (CONFIGRET printed).
int reenumerate_selected_apple_usb(std::string_view serial,
    std::uint64_t deadline = 0);
