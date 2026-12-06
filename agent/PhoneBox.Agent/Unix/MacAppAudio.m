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

// A running tap: one application captured and played back on one output.
typedef struct {
    AudioObjectID tap;
    AudioObjectID aggregate;
    AudioDeviceIOProcID proc;
    _Atomic float gain;
    _Atomic float peak; // loudest input sample since the last listing, before the gain
    char output[256];   // the output UID the aggregate plays on
} PBTap;

// What the user asked for, per process id: @[level 0-1, muted]. It outlives the tap, so an application that briefly
// lets go of its audio, or an output change whose new tap cannot be made at once, keeps its level and gets a tap again.
static NSMutableDictionary<NSNumber *, NSArray<NSNumber *> *> *gWanted;
static NSMutableDictionary<NSNumber *, NSValue *> *gTaps;
static dispatch_queue_t gQueue;
static NSLock *gLock;

static void SyncAllLocked(void);

static void Init(void) {
    static dispatch_once_t once;
    dispatch_once(&once, ^{
        gWanted = [NSMutableDictionary new];
        gTaps = [NSMutableDictionary new];
        gLock = [NSLock new];
        gQueue = dispatch_queue_create("phonebox.app-audio", DISPATCH_QUEUE_SERIAL);
        // a new output, or an application gaining or losing its audio client: move or remake the taps at once, not only
        // when the phone next asks (with no panel open nobody asks, and a tapped application would stay silent)
        AudioObjectPropertyListenerBlock sync = ^(UInt32 count, const AudioObjectPropertyAddress *addresses) {
            (void)count; (void)addresses;
            @autoreleasepool { [gLock lock]; SyncAllLocked(); [gLock unlock]; }
        };
        AudioObjectPropertyAddress output = {kAudioHardwarePropertyDefaultOutputDevice, kAudioObjectPropertyScopeGlobal, kAudioObjectPropertyElementMain};
        AudioObjectPropertyAddress processes = {kAudioHardwarePropertyProcessObjectList, kAudioObjectPropertyScopeGlobal, kAudioObjectPropertyElementMain};
        AudioObjectAddPropertyListenerBlock(kAudioObjectSystemObject, &output, gQueue, sync);
        AudioObjectAddPropertyListenerBlock(kAudioObjectSystemObject, &processes, gQueue, sync);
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
            // stopping from outside the IOProc waits for a running cycle to finish, so freeing t below is safe
            AudioDeviceStop(t->aggregate, t->proc);
            AudioDeviceDestroyIOProcID(t->aggregate, t->proc);
        }
        AudioHardwareDestroyAggregateDevice(t->aggregate);
    }
    if (t->tap) AudioHardwareDestroyProcessTap(t->tap);
    free(t);
}

static float Gain(float level, int muted) { return muted ? 0.f : level * level; } // a squared fader feels even across its travel

static PBTap *Create(AudioObjectID process, pid_t pid, NSString *output, OSStatus *error) {
    CATapDescription *desc = [[CATapDescription alloc] initStereoMixdownOfProcesses:@[@(process)]];
    desc.muteBehavior = CATapMutedWhenTapped;
    desc.privateTap = YES;
    desc.name = @"PhoneDeck app volume";
    PBTap *t = calloc(1, sizeof(PBTap));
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
    // no dispatch queue: the block runs on the device's own real-time IO thread, one per tap, so several tapped
    // applications never wait on each other
    *error = AudioDeviceCreateIOProcIDWithBlock(&t->proc, t->aggregate, NULL,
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

static void DropTapLocked(NSNumber *pid) {
    NSValue *v = gTaps[pid];
    if (!v) return;
    [gTaps removeObjectForKey:pid];
    Destroy(v.pointerValue);
}

static BOOL ProcessGone(pid_t pid) { return kill(pid, 0) == -1 && errno == ESRCH; }

// Brings one process's tap in line with what was asked: a tap on the current output with the wanted gain, or none.
// A process with no audio object right now keeps its wish and gets a tap when it plays again.
static OSStatus SyncLocked(NSNumber *pid, NSString *output) {
    NSArray<NSNumber *> *want = gWanted[pid];
    if (!want || ProcessGone(pid.intValue)) { [gWanted removeObjectForKey:pid]; DropTapLocked(pid); return want ? 'npro' : noErr; }
    float level = want[0].floatValue; int muted = want[1].intValue;
    PBTap *t = [gTaps[pid] pointerValue];
    if (t && (!output || strcmp(t->output, output.UTF8String) == 0)) { atomic_store(&t->gain, Gain(level, muted)); return noErr; }
    if (!output) return 'nout';
    AudioObjectID process = ProcessObjectFor(pid.intValue);
    if (process == 0) { DropTapLocked(pid); return 'npro'; }
    DropTapLocked(pid); // made on an output that is no longer the current one
    OSStatus error = noErr;
    if (!(t = Create(process, pid.intValue, output, &error))) return error;
    atomic_store(&t->gain, Gain(level, muted));
    gTaps[pid] = [NSValue valueWithPointer:t];
    return noErr;
}

static void SyncAllLocked(void) {
    NSString *output = DefaultOutputUID();
    for (NSNumber *pid in gWanted.allKeys) SyncLocked(pid, output);
}

// Recording what an application plays needs the "System Audio Recording" permission. Without it a tap delivers silence
// while still muting the application, so no tap is made until it is granted. TCC has no public call for this service;
// these are the ones Apple's own tools use, looked up at run time.
static CFStringRef const AudioCapture = CFSTR("kTCCServiceAudioCapture");

static void *Tcc(const char *symbol) {
    static void *tcc;
    static dispatch_once_t once;
    dispatch_once(&once, ^{ tcc = dlopen("/System/Library/PrivateFrameworks/TCC.framework/Versions/A/TCC", RTLD_NOW); });
    return tcc ? dlsym(tcc, symbol) : NULL;
}

/// 0 granted, 1 denied, 2 not asked yet, 3 cannot be checked (the private call is gone: taps are allowed, and macOS
/// decides).
int32_t pb_app_audio_permission(void) {
    int (*preflight)(CFStringRef, CFDictionaryRef) = Tcc("TCCAccessPreflight");
    if (!preflight) return 3;
    int r = preflight(AudioCapture, NULL);
    return r == 0 ? 0 : r == 1 ? 1 : 2;
}

/// Asks for the permission (macOS shows its prompt once); the answer arrives later, so this does not wait for it.
void pb_app_audio_request_permission(void) {
    void (*request)(CFStringRef, CFDictionaryRef, void (^)(BOOL)) = Tcc("TCCAccessRequest");
    if (request) request(AudioCapture, NULL, ^(BOOL granted) { (void)granted; });
}

/// Sets an application's level: volume 0-100 and mute. 0 on success, otherwise a Core Audio status (or 'npro' when the
/// process has no audio object, 'nout' with no output, 'perm' without the recording permission: the caller asks for it).
int32_t pb_app_audio_set(int32_t pid, int32_t volume, int32_t muted) {
    @autoreleasepool {
        Init();
        float level = (float)MAX(0, MIN(100, volume)) / 100.f;
        NSNumber *key = @(pid);
        [gLock lock];
        @try {
            if (level >= 1.f && !muted) { [gWanted removeObjectForKey:key]; DropTapLocked(key); return 0; }
            int permission = gTaps[key] ? 0 : pb_app_audio_permission();
            if (permission == 1 || permission == 2) return 'perm';
            NSArray *before = gWanted[key];
            gWanted[key] = @[@(level), @(muted ? 1 : 0)];
            OSStatus error = SyncLocked(key, DefaultOutputUID());
            if (error != noErr) { if (before) gWanted[key] = before; else [gWanted removeObjectForKey:key]; }
            return error;
        } @finally { [gLock unlock]; }
    }
}

static NSString *Field(NSString *s) {
    return [[s stringByReplacingOccurrencesOfString:@"\t" withString:@" "] stringByReplacingOccurrencesOfString:@"\n" withString:@" "];
}

/// Writes the processes playing audio (and every one with a level set) as tab-separated lines
/// "pid\tvolume\tmuted\tactive\tpeak\tname\tbundle" (peak 0-1, of a tapped app only)
/// into buf. Returns the bytes needed (call again with a larger buffer when it exceeds size), or -1.
int32_t pb_app_audio_list(char *buf, int32_t size) {
    @autoreleasepool {
        Init();
        NSMutableString *s = [NSMutableString string];
        [gLock lock];
        @try {
            SyncAllLocked();
            NSMutableSet *seen = [NSMutableSet set];
            for (NSNumber *n in ProcessObjects()) {
                AudioObjectID obj = n.unsignedIntValue;
                pid_t pid = ProcessPid(obj);
                if (pid <= 0 || pid == getpid() || [seen containsObject:@(pid)]) continue;
                NSArray<NSNumber *> *want = gWanted[@(pid)];
                BOOL running = RunningOutput(obj);
                if (!running && !want) continue;
                [seen addObject:@(pid)];
                PBTap *t = [gTaps[@(pid)] pointerValue];
                float level = want ? want[0].floatValue : 1.f; int muted = want ? want[1].intValue : 0;
                NSString *bundle = Field(BundleID(obj) ?: @"");
                NSString *name = Field(AppName(pid, bundle) ?: bundle);
                float peak = t ? atomic_exchange(&t->peak, 0.f) * Gain(level, muted) : 0.f;
                [s appendFormat:@"%d\t%d\t%d\t%d\t%.4f\t%@\t%@\n", pid, (int)lroundf(level * 100), muted, running ? 1 : 0, MIN(peak, 1.f), name, bundle];
            }
        } @finally { [gLock unlock]; }
        const char *utf8 = s.UTF8String;
        int32_t need = (int32_t)strlen(utf8);
        if (buf && size > need) memcpy(buf, utf8, need + 1);
        return need;
    }
}

/// Removes every tap and every level set, so every application plays on its normal path again.
void pb_app_audio_reset(void) {
    @autoreleasepool {
        Init();
        [gLock lock];
        for (NSNumber *pid in gTaps.allKeys) DropTapLocked(pid);
        [gWanted removeAllObjects];
        [gLock unlock];
    }
}
