// Included before every encoder source file. Blocks of 128 KB or more come straight from the system and
// go back to it when freed. malloc keeps freed large blocks for later, so Navi would hold about
// 600 MB after a small file is done.
#ifndef NAVI_LARGE_BLOCKS_H
#define NAVI_LARGE_BLOCKS_H

#include <errno.h>
#include <malloc/malloc.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>

#define NAVI_LARGE ((size_t)1 << 17)
#define NAVI_PAGE ((size_t)16384)

// The page before the block holds the length of the whole mapping.
static inline void* navi_map(size_t size) {
    if (size > SIZE_MAX - 2 * NAVI_PAGE) {
        return NULL;
    }
    size_t length = (size + 2 * NAVI_PAGE - 1) & ~(NAVI_PAGE - 1);
    void*  base   = mmap(NULL, length, PROT_READ | PROT_WRITE, MAP_PRIVATE | MAP_ANON, -1, 0);
    if (base == MAP_FAILED) {
        return NULL;
    }
    *(size_t*)base = length;
    return (char*)base + NAVI_PAGE;
}

// malloc does not know our blocks, so it reports their size as 0.
static inline int navi_is_mapped(const void* block) {
    return block && ((uintptr_t)block & (NAVI_PAGE - 1)) == 0 && malloc_size(block) == 0;
}

static inline void* navi_malloc(size_t size) {
    return size >= NAVI_LARGE ? navi_map(size) : malloc(size);
}

static inline void* navi_calloc(size_t count, size_t size) {
    size_t total;
    if (__builtin_mul_overflow(count, size, &total)) {
        return NULL;
    }
    return total >= NAVI_LARGE ? navi_map(total) : calloc(count, size);
}

static inline void navi_free(void* block) {
    if (navi_is_mapped(block)) {
        void* base = (char*)block - NAVI_PAGE;
        munmap(base, *(size_t*)base);
    } else {
        free(block);
    }
}

static inline void* navi_realloc(void* block, size_t size) {
    int mapped = navi_is_mapped(block);
    if (!mapped && size < NAVI_LARGE) {
        return realloc(block, size);
    }
    void* moved = navi_malloc(size);
    if (moved && block) {
        size_t old = mapped ? *(size_t*)((char*)block - NAVI_PAGE) - NAVI_PAGE : malloc_size(block);
        memcpy(moved, block, old < size ? old : size);
        navi_free(block);
    }
    return moved;
}

static inline int navi_posix_memalign(void** block, size_t alignment, size_t size) {
    if (size < NAVI_LARGE || alignment > NAVI_PAGE) {
        return posix_memalign(block, alignment, size);
    }
    *block = navi_map(size);
    return *block ? 0 : ENOMEM;
}

#define malloc(size) navi_malloc(size)
#define calloc(count, size) navi_calloc(count, size)
#define realloc(block, size) navi_realloc(block, size)
#define free(block) navi_free(block)
#define posix_memalign(block, alignment, size) navi_posix_memalign(block, alignment, size)

#endif
