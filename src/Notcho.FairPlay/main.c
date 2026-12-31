/*
 * notcho-fairplay: the FairPlay steps of AirPlay screen mirroring, as a program of its own.
 *
 * Copyright (C) 2026 Shiny Software
 *
 * This program is free software: you can redistribute it and/or modify it under the terms of the GNU
 * General Public License as published by the Free Software Foundation, either version 3 of the License,
 * or (at your option) any later version. It is distributed WITHOUT ANY WARRANTY; see playfair/LICENSE.md.
 *
 * It's separate from Notcho because playfair, the only implementation of these steps, is GPL: Notcho runs
 * this program and talks to it over its standard input and output, and never links it.
 *
 * Protocol, one exchange at a time, all lengths big-endian:
 *   request:  op (1 byte), length (2 bytes), payload
 *   reply:    status (1 byte, 0 = ok), length (2 bytes), payload
 * ops:
 *   1 setup      payload: the 16-byte /fp-setup request        reply: 142 bytes
 *   2 handshake  payload: the 164-byte /fp-setup request       reply: 32 bytes
 *   3 decrypt    payload: that 164-byte request + the 72-byte ekey from SETUP   reply: the 16-byte AES key
 * It keeps nothing between requests: Notcho holds the handshake for each connection.
 */
#include <stdio.h>
#include <string.h>
#ifdef _WIN32
#include <fcntl.h>
#include <io.h>
#endif
#include "playfair/playfair.h"
#include "replies.h"

static int read_exact(unsigned char *buffer, size_t length)
{
    return fread(buffer, 1, length, stdin) == length;
}

static void reply(unsigned char status, const unsigned char *payload, unsigned short length)
{
    unsigned char head[3] = { status, (unsigned char)(length >> 8), (unsigned char)(length & 0xff) };
    fwrite(head, 1, 3, stdout);
    if (length)
        fwrite(payload, 1, length, stdout);
    fflush(stdout);
}

int main(void)
{
    unsigned char head[3];
    unsigned char payload[512];

#ifdef _WIN32
    /* Windows opens both in text mode, which would turn the protocol's bytes into line endings. */
    _setmode(_fileno(stdin), _O_BINARY);
    _setmode(_fileno(stdout), _O_BINARY);
#endif

    while (read_exact(head, 3)) {
        unsigned short length = (unsigned short)((head[1] << 8) | head[2]);
        if (length > sizeof(payload) || !read_exact(payload, length))
            return 1;

        switch (head[0]) {
        case 1: /* setup */
            if (length != 16 || payload[4] != 0x03 || payload[14] >= 4) {
                reply(1, NULL, 0);
                break;
            }
            reply(0, reply_message[payload[14]], 142);
            break;

        case 2: { /* handshake */
            unsigned char out[32];
            /* Byte 12 is the mode (0 to 3) playfair indexes its tables with: anything else would read past them. */
            if (length != 164 || payload[4] != 0x03 || payload[12] >= 4) {
                reply(1, NULL, 0);
                break;
            }
            memcpy(out, fp_header, 12);
            memcpy(out + 12, payload + 144, 20);
            reply(0, out, 32);
            break;
        }

        case 3: { /* decrypt */
            unsigned char key[16];
            if (length != 164 + 72 || payload[12] >= 4) {
                reply(1, NULL, 0);
                break;
            }
            playfair_decrypt(payload, payload + 164, key);
            reply(0, key, 16);
            break;
        }

        default:
            reply(2, NULL, 0);
            break;
        }
    }
    return 0;
}
