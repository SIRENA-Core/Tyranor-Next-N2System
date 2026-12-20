#pragma once
#include <stdint.h>
typedef struct {
    const uint8_t *pixels;
    uint32_t width, height, stride;
} n2system_frame_info;
int n2system_abi_version(void);
int n2system_create(const char *, const char *, int, int, void **);
int n2system_create_with_renderer(const char *, const char *, int prefer_gles, void **);
void n2system_destroy(void *);
int n2system_event(void *, int, int, float, float);
int n2system_pause(void *, int);
int n2system_tick(void *, double);
int n2system_frame(void *, n2system_frame_info *);
int n2system_status(void *);
const char *n2system_last_error(void *);
