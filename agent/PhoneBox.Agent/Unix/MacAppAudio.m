// Per-application volume on macOS through Core Audio process taps (macOS 14.2+), with no virtual driver.
//
// An application whose level is changed gets a private tap that mutes it at the source (CATapMutedWhenTapped) and a
// private aggregate device on the current output whose IOProc plays the tapped audio back times a gain. At 100 % and
// unmuted the tap is removed, so the application plays on its normal path again.

#import <AppKit/AppKit.h>
#import <CoreAudio/CoreAudio.h>
#import <CoreAudio/AudioHardwareTapping.h>
#import <CoreAudio/CATapDescription.h>
#include <dlfcn.h>
#include <libproc.h>
#include <stdatomic.h>

typedef struct {
    pid_t pid;
    AudioObjectID tap;
    AudioObjectID aggregate;
    AudioDeviceIOProcID proc;
    _Atomic float gain;
    _Atomic float peak; // loudest input sample since the last listing, before the gain
    float level;   // 0-1 as the user set it
    int muted;
    char output[256]; // the output UID the aggregate plays on
} PBTap;

static NSMutableDictionary<NSNumber *, NSValue *> *gTaps;
static dispatch_queue_t gQueue;
static NSLock *gLock;

static void Init(void) {
    static dispatch_once_t once;
    dispatch_once(&once, ^{
        gTaps = [NSMutableDictionary new];
        gLock = [NSLock new];
        gQueue = dispatch_queue_create("phonebox.app-audio", DISPATCH_QUEUE_SERIAL);
    });
}

static OSStatus GetData(AudioObjectID obj, AudioObjectPropertySelector sel, UInt32 *size, void *data) {
    AudioObjectPropertyAddress a = {sel, kAudioObjectPropertyScopeGlobal, kAudioObjectPropertyElementMain};
    return AudioObjectGetPropertyData(obj, &a, 0, NULL, size, data);
}

static NSString *DefaultOutputUID(void) {
    AudioObjectID dev = 0;
    UInt32 size = sizeof dev;
    if (GetData(kAudioObjectSystemObject, kAudioHardwarePropertyDefaultOutputDevice, &size, &dev) != noErr || dev == 0) return nil;
    CFStringRef uid = NULL;
    size = sizeof uid;
    if (GetData(dev, kAudioDevicePropertyDeviceUID, &size, &uid) != noErr || uid == NULL) return nil;
    return (__bridge_transfer NSString *)uid;
}

static NSArray<NSNumber *> *ProcessObjects(void) {
    AudioObjectPropertyAddress a = {kAudioHardwarePropertyProcessObjectList, kAudioObjectPropertyScopeGlobal, kAudioObjectPropertyElementMain};
    UInt32 size = 0;
    if (AudioObjectGetPropertyDataSize(kAudioObjectSystemObject, &a, 0, NULL, &size) != noErr || size == 0) return @[];
    UInt32 count = size / sizeof(AudioObjectID);
    AudioObjectID *ids = calloc(count, sizeof(AudioObjectID));
    NSMutableArray *out = [NSMutableArray array];
    if (AudioObjectGetPropertyData(kAudioObjectSystemObject, &a, 0, NULL, &size, ids) == noErr)
        for (UInt32 i = 0; i < size / sizeof(AudioObjectID); i++) [out addObject:@(ids[i])];
    free(ids);
    return out;
}

static pid_t ProcessPid(AudioObjectID obj) {
    pid_t pid = -1;
    UInt32 size = sizeof pid;
    return GetData(obj, kAudioProcessPropertyPID, &size, &pid) == noErr ? pid : -1;
}

static AudioObjectID ProcessObjectFor(pid_t pid) {
    for (NSNumber *n in ProcessObjects())
        if (ProcessPid(n.unsignedIntValue) == pid) return n.unsignedIntValue;
    return 0;
}

static BOOL RunningOutput(AudioObjectID obj) {
    UInt32 running = 0, size = sizeof running;
    return GetData(obj, kAudioProcessPropertyIsRunningOutput, &size, &running) == noErr && running != 0;
}

static NSString *BundleID(AudioObjectID obj) {
    CFStringRef s = NULL;
    UInt32 size = sizeof s;
    if (GetData(obj, kAudioProcessPropertyBundleID, &size, &s) != noErr || s == NULL) return nil;
    return (__bridge_transfer NSString *)s;
}

// The application a process plays for: a helper ("com.google.Chrome.helper.Renderer") is named after its app.
static NSString *AppName(pid_t pid, NSString *bundle) {
    NSRunningApplication *app = [NSRunningApplication runningApplicationWithProcessIdentifier:pid];
    if (bundle.length > 0) {
        NSRange helper = [bundle rangeOfString:@".helper" options:NSCaseInsensitiveSearch];
        NSString *owner = helper.location != NSNotFound ? [bundle substringToIndex:helper.location] : bundle;
        NSRunningApplication *main = [NSRunningApplication runningApplicationsWithBundleIdentifier:owner].firstObject;
        if (main.localizedName.length > 0) return main.localizedName;
        if (helper.location == NSNotFound && app.localizedName.length > 0) return app.localizedName;
        NSURL *url = [[NSWorkspace sharedWorkspace] URLForApplicationWithBundleIdentifier:owner];
        if (url) return [[NSFileManager defaultManager] displayNameAtPath:url.path].stringByDeletingPathExtension;
    }
    if (app.localizedName.length > 0) return app.localizedName;
    char name[2 * MAXCOMLEN + 1] = {0};
    return proc_name(pid, name, sizeof name) > 0 ? @(name) : nil;
}

static void Destroy(PBTap *t) {
    if (t->aggregate) {
        if (t->proc) {
            AudioDeviceStop(t->aggregate, t->proc);
            AudioDeviceDestroyIOProcID(t->aggregate, t->proc);
        }
        AudioHardwareDestroyAggregateDevice(t->aggregate);
    }
    if (t->tap) AudioHardwareDestroyProcessTap(t->tap);
    free(t);
}

static float Gain(float level, int muted) { return muted ? 0.f : level * level; } // a squared fader feels even across its travel

static PBTap *Create(pid_t pid, NSString *output, OSStatus *error) {
    AudioObjectID process = ProcessObjectFor(pid);
    if (process == 0) { *error = 'npro'; return NULL; }
    CATapDescription *desc = [[CATapDescription alloc] initStereoMixdownOfProcesses:@[@(process)]];
    desc.muteBehavior = CATapMutedWhenTapped;
    desc.privateTap = YES;
    desc.name = @"PhoneDeck app volume";
    PBTap *t = calloc(1, sizeof(PBTap));
    t->pid = pid;
    strlcpy(t->output, output.UTF8String, sizeof t->output);
    if ((*error = AudioHardwareCreateProcessTap(desc, &t->tap)) != noErr) { t->tap = 0; Destroy(t); return NULL; }
    NSDictionary *agg = @{
        @kAudioAggregateDeviceNameKey: @"PhoneDeck app volume",
        @kAudioAggregateDeviceUIDKey: [NSString stringWithFormat:@"phonedeck.app-volume.%d.%@", pid, NSUUID.UUID.UUIDString],
        @kAudioAggregateDeviceIsPrivateKey: @YES,
        @kAudioAggregateDeviceIsStackedKey: @NO,
        @kAudioAggregateDeviceTapAutoStartKey: @YES,
        @kAudioAggregateDeviceMainSubDeviceKey: output,
        @kAudioAggregateDeviceSubDeviceListKey: @[@{@kAudioSubDeviceUIDKey: output}],
        @kAudioAggregateDeviceTapListKey: @[@{@kAudioSubTapUIDKey: desc.UUID.UUIDString, @kAudioSubTapDriftCompensationKey: @YES}],
    };
    if ((*error = AudioHardwareCreateAggregateDevice((__bridge CFDictionaryRef)agg, &t->aggregate)) != noErr) { t->aggregate = 0; Destroy(t); return NULL; }
    PBTap *self = t;
    *error = AudioDeviceCreateIOProcIDWithBlock(&t->proc, t->aggregate, gQueue,
        ^(const AudioTimeStamp *now, const AudioBufferList *in, const AudioTimeStamp *inTime, AudioBufferList *out, const AudioTimeStamp *outTime) {
            float gain = atomic_load_explicit(&self->gain, memory_order_relaxed);
            // the tap delivers interleaved float stereo; the output may have any channel count, interleaved or not
            const AudioBuffer *src = in->mNumberBuffers > 0 ? &in->mBuffers[0] : NULL;
            UInt32 srcCh = src ? MAX(src->mNumberChannels, 1) : 1;
            UInt32 srcFrames = src && src->mData ? src->mDataByteSize / (srcCh * sizeof(float)) : 0;
            const float *s = src ? src->mData : NULL;
            float peak = atomic_load_explicit(&self->peak, memory_order_relaxed);
            for (UInt32 i = 0; s && i < srcFrames * srcCh; i++) peak = fmaxf(peak, fabsf(s[i]));
            atomic_store_explicit(&self->peak, peak, memory_order_relaxed);
            UInt32 outChTotal = 0;
            for (UInt32 b = 0; b < out->mNumberBuffers; b++) {
                AudioBuffer *dst = &out->mBuffers[b];
                UInt32 ch = MAX(dst->mNumberChannels, 1);
                UInt32 frames = dst->mDataByteSize / (ch * sizeof(float));
                float *d = dst->mData;
                if (!d) continue;
                for (UInt32 f = 0; f < frames; f++)
                    for (UInt32 c = 0; c < ch; c++)
                        d[f * ch + c] = f < srcFrames && s ? s[f * srcCh + (outChTotal + c) % srcCh] * gain : 0.f;
                outChTotal += ch;
            }
        });
    if (*error != noErr) { t->proc = NULL; Destroy(t); return NULL; }
    if ((*error = AudioDeviceStart(t->aggregate, t->proc)) != noErr) { Destroy(t); return NULL; }
    return t;
}

// Recording what an application plays needs the "System Audio Recording" permission. Without it a tap delivers silence
// while still muting the application, so no tap is made until it is granted. TCC has no public call for this service;
// these are the ones Apple's own tools use, looked up at run time so a missing symbol only reports "unknown".
static CFStringRef const AudioCapture = CFSTR("kTCCServiceAudioCapture");

/// 0 granted, 1 denied, 2 not asked yet (or unknown).
int32_t pb_app_audio_permission(void) {
    static int (*preflight)(CFStringRef, CFDictionaryRef);
    static dispatch_once_t once;
    dispatch_once(&once, ^{
        void *tcc = dlopen("/System/Library/PrivateFrameworks/TCC.framework/Versions/A/TCC", RTLD_NOW);
        if (tcc) preflight = dlsym(tcc, "TCCAccessPreflight");
    });
    if (!preflight) return 2;
    int r = preflight(AudioCapture, NULL);
    return r == 0 ? 0 : r == 1 ? 1 : 2;
}

/// Asks for the permission (macOS shows its prompt once); the answer arrives later, so this does not wait for it.
void pb_app_audio_request_permission(void) {
    static void (*request)(CFStringRef, CFDictionaryRef, void (^)(BOOL));
    static dispatch_once_t once;
    dispatch_once(&once, ^{
        void *tcc = dlopen("/System/Library/PrivateFrameworks/TCC.framework/Versions/A/TCC", RTLD_NOW);
        if (tcc) request = dlsym(tcc, "TCCAccessRequest");
    });
    if (request) request(AudioCapture, NULL, ^(BOOL granted) { (void)granted; });
}

/// Sets an application's level: volume 0-100 and mute. 0 on success, otherwise a Core Audio status (or 'npro' when the
/// process has no audio object, 'nout' with no output, 'perm' without the recording permission).
int32_t pb_app_audio_set(int32_t pid, int32_t volume, int32_t muted) {
    @autoreleasepool {
        Init();
        float level = (float)MAX(0, MIN(100, volume)) / 100.f;
        [gLock lock];
        @try {
            NSValue *existing = gTaps[@(pid)];
            PBTap *t = existing ? existing.pointerValue : NULL;
            if (level >= 1.f && !muted) {
                if (t) { [gTaps removeObjectForKey:@(pid)]; Destroy(t); }
                return 0;
            }
            if (!t && pb_app_audio_permission() != 0) { pb_app_audio_request_permission(); return 'perm'; }
            NSString *output = DefaultOutputUID();
            if (!output) return 'nout';
            if (t && strcmp(t->output, output.UTF8String) != 0) { [gTaps removeObjectForKey:@(pid)]; Destroy(t); t = NULL; }
            if (!t) {
                OSStatus error = noErr;
                t = Create(pid, output, &error);
                if (!t) return error;
                gTaps[@(pid)] = [NSValue valueWithPointer:t];
            }
            t->level = level;
            t->muted = muted != 0;
            atomic_store(&t->gain, Gain(level, t->muted));
            return 0;
        } @finally { [gLock unlock]; }
    }
}

/// Writes the processes playing audio (and every tapped one) as tab-separated lines
/// "pid\tvolume\tmuted\tactive\tpeak\tname\tbundle" (peak 0-1, of a tapped app only)
/// into buf. Returns the bytes needed (call again with a larger buffer when it exceeds size), or -1.
int32_t pb_app_audio_list(char *buf, int32_t size) {
    @autoreleasepool {
        Init();
        NSMutableString *s = [NSMutableString string];
        [gLock lock];
        @try {
            NSMutableSet *seen = [NSMutableSet set];
            NSString *output = DefaultOutputUID();
            for (NSNumber *n in ProcessObjects()) {
                AudioObjectID obj = n.unsignedIntValue;
                pid_t pid = ProcessPid(obj);
                if (pid <= 0 || pid == getpid() || [seen containsObject:@(pid)]) continue;
                PBTap *t = [gTaps[@(pid)] pointerValue];
                BOOL running = RunningOutput(obj);
                if (!running && !t) continue;
                // the output changed since the tap was made: move it, or the app would go silent
                if (t && output && strcmp(t->output, output.UTF8String) != 0) {
                    float level = t->level; int muted = t->muted;
                    [gTaps removeObjectForKey:@(pid)]; Destroy(t); t = NULL;
                    OSStatus error = noErr;
                    if ((t = Create(pid, output, &error))) {
                        t->level = level; t->muted = muted; atomic_store(&t->gain, Gain(level, muted));
                        gTaps[@(pid)] = [NSValue valueWithPointer:t];
                    }
                }
                [seen addObject:@(pid)];
                NSString *bundle = BundleID(obj) ?: @"";
                NSString *name = AppName(pid, bundle) ?: bundle;
                name = [[name stringByReplacingOccurrencesOfString:@"\t" withString:@" "] stringByReplacingOccurrencesOfString:@"\n" withString:@" "];
                float peak = t ? atomic_exchange(&t->peak, 0.f) * Gain(t->level, t->muted) : 0.f;
                [s appendFormat:@"%d\t%d\t%d\t%d\t%.4f\t%@\t%@\n", pid, t ? (int)lroundf(t->level * 100) : 100, t ? t->muted : 0, running ? 1 : 0, MIN(peak, 1.f), name, bundle];
            }
            // a tapped process that ended: drop its tap
            for (NSNumber *pid in gTaps.allKeys)
                if (![seen containsObject:pid]) { Destroy([gTaps[pid] pointerValue]); [gTaps removeObjectForKey:pid]; }
        } @finally { [gLock unlock]; }
        const char *utf8 = s.UTF8String;
        int32_t need = (int32_t)strlen(utf8);
        if (buf && size > need) memcpy(buf, utf8, need + 1);
        return need;
    }
}

/// Removes every tap, so every application plays on its normal path again.
void pb_app_audio_reset(void) {
    @autoreleasepool {
        Init();
        [gLock lock];
        for (NSValue *v in gTaps.allValues) Destroy(v.pointerValue);
        [gTaps removeAllObjects];
        [gLock unlock];
    }
}
