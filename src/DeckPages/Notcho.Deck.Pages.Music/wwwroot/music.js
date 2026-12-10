// The Music page's artwork: fetched with the device token (an <img> can't send it) through the SDK's DeckFiles, and
// handed to .NET as an object URL. Each picture has its own name, so a track played again shows without a fetch. An ES
// module, which the Music page imports the first time it shows.
import { DeckFiles } from '../Notcho.Deck.Web.Sdk/deck-files.js';

let files = null;

export function start() {
    if (!files) files = new DeckFiles('music', 20, 1);
}

/** The artwork's object URL, or null when the computer has none by that name or can't be reached. */
export function artwork(name) {
    return files ? files.get(name) : Promise.resolve(null);
}

export function stop() {
    if (files) files.clear();
    files = null;
}
