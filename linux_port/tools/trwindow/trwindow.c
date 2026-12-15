// trwindow.so — LD_PRELOAD helper for the Unity 5.3 Linux player.
//
// The 5.3 player maps its window without WM_CLASS or _NET_WM_ICON, so desktops (KDE/KWin, GNOME) cannot
// associate it with the .desktop entry: the taskbar shows a generic icon and the raw product name.
// When a top-level window is mapped, this sets WM_CLASS ("templerunoz", "TempleRunOz"), the window title
// and _NET_WM_ICON (pixels generated into icon_data.h from the APK's launcher icon at build time).
#define _GNU_SOURCE
#include <X11/Xatom.h>
#include <X11/Xlib.h>
#include <X11/Xutil.h>
#include <dlfcn.h>
#include <string.h>

#include "icon_data.h"  // static const unsigned long tr_icon[]; static const int tr_icon_len;

static const char kTitle[] = "Temple Run: Oz";

static void decorate(Display *dpy, Window w)
{
    Window root, parent, *children = NULL;
    unsigned int n = 0;
    if (!XQueryTree(dpy, w, &root, &parent, &children, &n)) {
        return;
    }
    if (children) {
        XFree(children);
    }
    if (parent != root) {
        return;  // only top-level windows
    }

    XClassHint hint;
    hint.res_name = (char *)"templerunoz";
    hint.res_class = (char *)"TempleRunOz";
    XSetClassHint(dpy, w, &hint);

    XStoreName(dpy, w, kTitle);
    Atom utf8 = XInternAtom(dpy, "UTF8_STRING", False);
    XChangeProperty(dpy, w, XInternAtom(dpy, "_NET_WM_NAME", False), utf8, 8, PropModeReplace,
                    (const unsigned char *)kTitle, (int)strlen(kTitle));

    // Format-32 properties are passed as arrays of long (Xlib convention, also on 64-bit).
    XChangeProperty(dpy, w, XInternAtom(dpy, "_NET_WM_ICON", False), XA_CARDINAL, 32, PropModeReplace,
                    (const unsigned char *)tr_icon, tr_icon_len);
}

int XMapWindow(Display *dpy, Window w)
{
    static int (*real)(Display *, Window);
    if (!real) {
        real = (int (*)(Display *, Window))dlsym(RTLD_NEXT, "XMapWindow");
    }
    decorate(dpy, w);
    return real(dpy, w);
}

int XMapRaised(Display *dpy, Window w)
{
    static int (*real)(Display *, Window);
    if (!real) {
        real = (int (*)(Display *, Window))dlsym(RTLD_NEXT, "XMapRaised");
    }
    decorate(dpy, w);
    return real(dpy, w);
}
