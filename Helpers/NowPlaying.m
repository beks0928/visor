// Системное «Сейчас играет» macOS для Visor.
// С macOS 15.4 MediaRemote отвечает только программам Apple, поэтому эта библиотека грузится в системный /usr/bin/perl
// (см. Sources/SystemNowPlaying.swift) и печатает одну строку JSON: какое приложение играет, песню, позицию, скорость.
// Только чтение: никаких команд воспроизведения отсюда не отправляется.
#import <AppKit/AppKit.h>
#include <dlfcn.h>

typedef void (*GetInfo)(dispatch_queue_t, void (^)(NSDictionary *));
typedef void (*GetPid)(dispatch_queue_t, void (^)(int));

void visor_now_playing(void *interp, void *cv) {
    @autoreleasepool {
        void *lib = dlopen("/System/Library/PrivateFrameworks/MediaRemote.framework/MediaRemote", RTLD_NOW);
        GetInfo info = lib ? (GetInfo)dlsym(lib, "MRMediaRemoteGetNowPlayingInfo") : NULL;
        GetPid pid = lib ? (GetPid)dlsym(lib, "MRMediaRemoteGetNowPlayingApplicationPID") : NULL;
        if (!info || !pid) { printf("{}\n"); fflush(stdout); return; }
        dispatch_queue_t queue = dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0);
        dispatch_semaphore_t done = dispatch_semaphore_create(0);
        __block int owner = 0;
        __block NSDictionary *now = nil;
        pid(queue, ^(int value) { owner = value; dispatch_semaphore_signal(done); });
        dispatch_semaphore_wait(done, dispatch_time(DISPATCH_TIME_NOW, 2 * NSEC_PER_SEC));
        info(queue, ^(NSDictionary *value) { now = value; dispatch_semaphore_signal(done); });
        dispatch_semaphore_wait(done, dispatch_time(DISPATCH_TIME_NOW, 2 * NSEC_PER_SEC));
        NSMutableDictionary *out = [NSMutableDictionary dictionary];
        NSString *bundle = owner > 0 ? [NSRunningApplication runningApplicationWithProcessIdentifier:owner].bundleIdentifier : nil;
        if (bundle) out[@"bundle"] = bundle;
        out[@"pid"] = @(owner);
        NSDictionary *keys = @{ @"kMRMediaRemoteNowPlayingInfoTitle": @"title", @"kMRMediaRemoteNowPlayingInfoArtist": @"artist",
                                @"kMRMediaRemoteNowPlayingInfoAlbum": @"album", @"kMRMediaRemoteNowPlayingInfoDuration": @"duration",
                                @"kMRMediaRemoteNowPlayingInfoElapsedTime": @"elapsed", @"kMRMediaRemoteNowPlayingInfoPlaybackRate": @"rate" };
        for (NSString *key in keys) {
            id value = now[key];
            if ([value isKindOfClass:[NSString class]] || [value isKindOfClass:[NSNumber class]]) out[keys[key]] = value;
        }
        NSDate *stamp = now[@"kMRMediaRemoteNowPlayingInfoTimestamp"];
        if ([stamp isKindOfClass:[NSDate class]]) out[@"timestamp"] = @(stamp.timeIntervalSince1970);
        NSData *json = [NSJSONSerialization dataWithJSONObject:out options:0 error:nil];
        printf("%s\n", json ? [[[NSString alloc] initWithData:json encoding:NSUTF8StringEncoding] UTF8String] : "{}");
        fflush(stdout);
    }
}

// Команда тому, что играет сейчас в macOS (вкладка браузера, приложение): как кнопки в Пункте управления.
// Что делать, передаётся в переменной VISOR_MR_COMMAND: play, pause, toggle, next, previous или seek:<секунды>.
typedef Boolean (*SendCommand)(int, NSDictionary *);
typedef void (*SetElapsed)(double);

void visor_command(void *interp, void *cv) {
    @autoreleasepool {
        const char *raw = getenv("VISOR_MR_COMMAND");
        void *lib = dlopen("/System/Library/PrivateFrameworks/MediaRemote.framework/MediaRemote", RTLD_NOW);
        SendCommand send = lib ? (SendCommand)dlsym(lib, "MRMediaRemoteSendCommand") : NULL;
        SetElapsed seek = lib ? (SetElapsed)dlsym(lib, "MRMediaRemoteSetElapsedTime") : NULL;
        if (!raw || !send) { printf("no\n"); fflush(stdout); return; }
        NSString *command = [NSString stringWithUTF8String:raw];
        Boolean ok = false;
        if ([command hasPrefix:@"seek:"]) {
            if (seek) { seek([[command substringFromIndex:5] doubleValue]); ok = true; }
        } else {
            NSDictionary *codes = @{ @"play": @0, @"pause": @1, @"toggle": @2, @"next": @4, @"previous": @5 };
            NSNumber *code = codes[command];
            if (code) ok = send(code.intValue, nil);
        }
        // Команда уходит асинхронно: короткая пауза, чтобы процесс не завершился раньше доставки.
        [NSThread sleepForTimeInterval:0.15];
        printf(ok ? "ok\n" : "no\n");
        fflush(stdout);
    }
}
