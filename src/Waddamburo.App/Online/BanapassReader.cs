using System.IO.Ports;

namespace Waddamburo.App.Online;

/// <summary>
/// The cabinet's BANAPASSPORT reader (H055: a Sony RC-S620/S behind RS232, 38400 8N1). One thread owns the port and
/// polls for a FeliCa card; its access code (Amusement IC: S_PAD0 decoded; others: from the IDm) is inserted like a card_1p button press.
/// Protocol notes: research/banapassport in the lab repository.
/// </summary>
internal sealed class BanapassReader : IDisposable
{
    private static readonly byte[] Ack = [0x00, 0x00, 0xFF, 0x00, 0xFF, 0x00];
    private const int ReplyMs = 300;
    private readonly Func<string?> _portName;
    private readonly CabinetPairing _pairing;
    private SerialPort? _open;
    private readonly Thread _thread;
    private readonly List<byte> _rx = [];
    private volatile bool _stop;

    /// <summary>Polls only while <paramref name="pairing"/> takes cards; <paramref name="portName"/> is read each
    /// round, so a port chosen in the service menu takes over at once (null: none).</summary>
    public BanapassReader(Func<string?> portName, CabinetPairing pairing)
    {
        _portName = portName;
        _pairing = pairing;
        _thread = new Thread(loop) { IsBackground = true, Name = "Banapass reader" };
        _thread.Start();
        // SIGTERM and other exits that skip the game's shutdown: the LED still goes off.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Dispose();
    }

    /// <summary>A port is set but isn't open (unplugged, or still opening).</summary>
    public bool Missing => _portName() is not null && _open is null;

    public void Dispose()
    {
        if (_stop)
            return;
        _stop = true;
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    /// <summary>The serial ports to offer (Linux: USB adapters, not the 32 built-in ttyS slots).</summary>
    public static string[] PortNames() =>
        [.. SerialPort.GetPortNames().Where(static name => !name.StartsWith("/dev/ttyS", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    private SerialPort _port => _open ?? throw new InvalidOperationException("The card reader port is closed.");

    // The LED off and the port closed (the reader goes dark, as when the game quits).
    private void close()
    {
        if (_open is not { } port)
            return;
        try
        {
            if (port.IsOpen)
            {
                rfOff();
                effect([0x01, 0x00]);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or TimeoutException) { }
        port.Dispose();
        _open = null;
        _rx.Clear();
    }

    private void loop()
    {
        string? held = null; // the card on the reader, once inserted: not again until it is taken off
        var misses = 0;
        byte? lit = null;
        var inserted = false; // our card's lookup is running: its outcome shows on the LED
        string? lastError = null;
        string? chosen = null;
        var chosenAt = 0L;
        while (!_stop)
        {
            try
            {
                var name = _portName();
                if (_open is { } current && current.PortName != name)
                    close();
                if (name is null)
                {
                    lit = null;
                    Thread.Sleep(500);
                    continue;
                }
                // A port chosen in the menu opens once it stays chosen 1.5 s: scrolling the list past other devices
                // (a controller's dongle) sends them nothing.
                if (name != chosen)
                    (chosen, chosenAt) = (name, Environment.TickCount64);
                if (_open is null && Environment.TickCount64 - chosenAt < 1500)
                {
                    Thread.Sleep(100);
                    continue;
                }
                if (_open is null)
                {
                    var port = new SerialPort(name, 38400, Parity.None, 8, StopBits.One) { DtrEnable = false, RtsEnable = false, WriteTimeout = 1000 };
                    try
                    {
                        port.Open();
                        // USB serial bridges can reset on open. Wait before sending even LED commands.
                        var readyAt = Environment.TickCount64 + 3000;
                        while (!_stop && _portName() == name && Environment.TickCount64 < readyAt)
                            Thread.Sleep(50);
                        if (_stop || _portName() != name)
                        {
                            port.Dispose();
                            continue;
                        }
                    }
                    catch
                    {
                        port.Dispose();
                        throw;
                    }
                    _open = port;
                    lit = null;
                    Console.WriteLine($"Card reader: {name} open.");
                }
                // LED (01 xx) and beeper (08 xx) as Green drives them (traced through Zucchini; pattern names from
                // AIC Pico): 05 slow blue flash while cards are taken; read: 0C green/blue; accepted: 11 green to blue
                // + chirp 81; no cards taken: 1B steady blue + 80 (beeper quiet). A refused card shows nothing.
                if (_pairing.Looking)
                {
                    Thread.Sleep(50);
                    continue;
                }
                var taking = _pairing.TakesCards;
                if (inserted)
                {
                    inserted = false;
                    if (!taking)
                    {
                        effect([0x01, 0x11]);
                        effect([0x08, 0x81]);
                        Thread.Sleep(1200); // the green-to-blue animation
                    }
                }
                var led = (byte)(taking ? 0x05 : 0x1B);
                if (led != lit)
                {
                    effect([0x01, led]);
                    if (!taking)
                    {
                        rfOff();
                        effect([0x08, 0x80]);
                    }
                    lit = led;
                }
                // With no cards taken, still watch the last one leave: it may come back as soon as they are again.
                if (!taking && held is null)
                {
                    Thread.Sleep(200);
                    continue;
                }
                // ponytail: 3 missed polls in a row = card taken off (a held card sometimes misses one).
                var code = readCard();
                if (code is not null)
                    misses = 0;
                else if (++misses >= 3 && held is not null)
                {
                    held = null;
                    if (!taking)
                        rfOff();
                }
                if (taking && code is not null && code != held && _pairing.Insert(code))
                {
                    held = code;
                    inserted = true;
                    Console.WriteLine("Card reader: card read.");
                    effect([0x01, 0x0C]);
                    lit = 0x0C;
                }
                lastError = null;
                Thread.Sleep(200);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException or ArgumentException)
            {
                if (lastError != exception.Message)
                    Console.Error.WriteLine($"Warning CARD READER: {_portName()}: {lastError = exception.Message}");
                _open?.Dispose(); // no LED command: the port failed
                _open = null;
                _rx.Clear();
                lit = null;
                Thread.Sleep(2000);
            }
        }
        close();
    }

    // 0E: LED (01 <pattern>) or beeper (08 <sound>). The reader answers 7F to one sent right after a reply.
    private void effect(byte[] payload)
    {
        Thread.Sleep(100);
        exchange(0x0E, payload);
    }

    // A card's 20-digit access code, or null: no Amusement IC card (or a failed read). The RF field stays on between
    // polls: on a weak supply the LED is dimmer with it on, so switching it each round made the waiting flash flicker.
    // A Type A card found is released by switching it off, or it would not answer again while held; FeliCa cards
    // answer every poll.
    private string? readCard()
    {
        var typeAFound = false;
        try
        {
            // FeliCa 212 kbps, any system code, request code 01 (system code in the reply). Then the transit system
            // code 0003: phone Suica/PASMO/ICOCA in express mode answer only that poll (as at a ticket gate).
            var target = exchange(0x4A, [0x01, 0x01, 0x00, 0xFF, 0xFF, 0x01, 0x00])
                ?? exchange(0x4A, [0x01, 0x01, 0x00, 0x00, 0x03, 0x01, 0x00]);
            if (target is not { Length: 22 } || target[0] != 1 || target[2] != 0x14 || target[3] != 1)
                return typeA(out typeAFound);
            var idm = target[4..12];
            if (target[20] != 0x88 || target[21] != 0xB4)
                return FelicaAccessCode(idm); // any other FeliCa card (transit, e-money, FeliCa Aime)
            // CommunicateThruEX, 100 ms: FeliCa Read Without Encryption, service 000B, block 0 (S_PAD0).
            byte[] read = [0x06, .. idm, 0x01, 0x0B, 0x00, 0x01, 0x80, 0x00];
            var reply = exchange(0xA0, [0xC8, 0x00, (byte)(read.Length + 1), .. read]);
            if (reply is not { Length: 30 } || reply[0] != 0 || reply[1] != 29 || reply[2] != 0x07
                || !reply.AsSpan(3, 8).SequenceEqual(idm) || reply[11] != 0 || reply[12] != 0 || reply[13] != 1)
                return null;
            return DecodeAccessCode(reply.AsSpan(14, 16));
        }
        finally
        {
            if (typeAFound)
                rfOff();
        }
    }

    private void rfOff() => exchange(0x32, [0x01, 0x00]);

    // ISO 14443 Type A at 106 kbps (MIFARE, NTAG stickers, most gym and access cards): its code, or null (none, or a
    // random UID: phones' payment cards, some ID cards). Reply: NbTg, Tg, ATQA[2], SAK, UID length, UID.
    private string? typeA(out bool found)
    {
        var target = exchange(0x4A, [0x01, 0x00]);
        found = target is [not 0, ..];
        if (target is not { Length: >= 6 } || target[0] != 1 || target[5] is not (4 or 7 or 10) || target.Length < 6 + target[5])
            return null;
        var uid = target[6..(6 + target[5])];
        // MIFARE Classic (SAK bit 3): maybe an old Banapassport, whose printed code the server knows from block 1.
        if (uid.Length == 4 && (target[4] & 0x08) != 0 && banapassCode(uid) is { } banapass)
            return banapass.Length == 0 ? null : banapass;
        return TypeAAccessCode(uid);
    }

    private byte[]? _mifareKey;
    private long _mifareKeyAt = long.MinValue;
    private readonly Dictionary<string, string> _banapassCodes = [];

    // An old MIFARE Banapassport's printed code; "" for one the server could not decode now (not read this time); null:
    // not a Banapassport (another MIFARE card: its UID code). Block 1 is 00 02 "NBGIC" <profile> + 8 encrypted bytes.
    private string? banapassCode(byte[] uid)
    {
        var id = Convert.ToHexString(uid);
        if (_banapassCodes.TryGetValue(id, out var known))
            return known;
        // The key comes from the server (never in the game's files or ours); asked again a minute after a failure.
        if (_mifareKey is null && Environment.TickCount64 - _mifareKeyAt > 60_000)
        {
            _mifareKeyAt = Environment.TickCount64;
            _mifareKey = _pairing.MifareKey();
        }
        if (_mifareKey is null)
            return null;
        // InDataExchange: MIFARE authenticate block 1 with key A, then read it (status 00 + 16 bytes).
        if (exchange(0x40, [0x01, 0x60, 0x01, .. _mifareKey, .. uid]) is not [0x00]
            || exchange(0x40, [0x01, 0x30, 0x01]) is not { Length: 17 } read || read[0] != 0
            || !read.AsSpan(1, 7).SequenceEqual("\0\u0002NBGIC"u8))
            return null;
        // ponytail: an undecodable block is asked again on every poll while held (keys missing on the server); cache it if that matters.
        if (_pairing.MifareCode(read[1..]) is not { } code)
            return "";
        _banapassCodes[id] = code;
        return code;
    }

    /// <summary>A Type A card's access code: "0009" then its UID in decimal (low 16 digits), or null for a random UID
    /// (4 bytes starting 08: a new one every tap, so no card to remember).</summary>
    internal static string? TypeAAccessCode(ReadOnlySpan<byte> uid)
    {
        if (uid.Length == 4 && uid[0] == 0x08)
            return null;
        // ponytail: 10-byte UIDs keep their last 8 bytes (rare; collisions need equal tails).
        Span<byte> tail = stackalloc byte[8];
        var used = uid[Math.Max(0, uid.Length - 8)..];
        used.CopyTo(tail[(8 - used.Length)..]);
        return "0009" + (System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(tail) % 10_000_000_000_000_000UL).ToString("D16", System.Globalization.CultureInfo.InvariantCulture);
    }

    // One command: the reply's body after D5 <command+1>, or null (rejected, or no reply in time: then cancelled).
    private byte[]? exchange(byte command, byte[] payload)
    {
        byte[] body = [0xD4, command, .. payload];
        byte sum = 0;
        foreach (var b in body)
            sum += b;
        byte[] frame = [0x00, 0x00, 0xFF, (byte)body.Length, (byte)-body.Length, .. body, (byte)-sum, 0x00];
        _port.Write(frame, 0, frame.Length);
        var deadline = Environment.TickCount64 + ReplyMs;
        while (nextFrame(deadline) is { } reply)
        {
            if (reply.Length >= 2 && reply[0] == 0xD5 && reply[1] == command + 1)
            {
                _port.Write(Ack, 0, Ack.Length);
                return reply[2..];
            }
            if (reply is [0x7F])
            {
                _port.Write(Ack, 0, Ack.Length);
                return null;
            }
            if (reply is [0xFF])
                return null; // NACK
            // ACK (empty) or the request's echo: keep waiting
        }
        _port.Write(Ack, 0, Ack.Length); // cancels a pending poll
        return null;
    }

    // The next frame's body (empty: ACK, [FF]: NACK), or null at the deadline.
    private byte[]? nextFrame(long deadline)
    {
        var buffer = new byte[256];
        while (true)
        {
            if (parse() is { } frame)
                return frame;
            var left = deadline - Environment.TickCount64;
            if (left <= 0)
                return null;
            _port.ReadTimeout = (int)Math.Min(left, 50);
            try
            {
                var count = _port.Read(buffer, 0, buffer.Length);
                _rx.AddRange(buffer.AsSpan(0, count));
            }
            catch (TimeoutException)
            {
            }
        }
    }

    private byte[]? parse()
    {
        while (true)
        {
            var start = -1;
            for (var i = 0; i + 2 < _rx.Count; i++)
                if (_rx[i] == 0 && _rx[i + 1] == 0 && _rx[i + 2] == 0xFF) { start = i; break; }
            if (start < 0)
            {
                _rx.RemoveRange(0, Math.Max(0, _rx.Count - 2)); // noise; keep a possible preamble start
                return null;
            }
            _rx.RemoveRange(0, start);
            if (_rx.Count < 5)
                return null;
            int length = _rx[3], lcs = _rx[4];
            if ((length, lcs) is (0, 0xFF) or (0xFF, 0))
            {
                if (_rx.Count < 6)
                    return null;
                _rx.RemoveRange(0, 6);
                return length == 0 ? [] : [0xFF];
            }
            if (length == 0 || (byte)(length + lcs) != 0)
            {
                _rx.RemoveAt(0);
                continue;
            }
            if (_rx.Count < length + 7)
                return null;
            byte sum = 0;
            for (var i = 5; i < length + 6; i++)
                sum += _rx[i];
            if (sum != 0 || _rx[length + 6] != 0)
            {
                _rx.RemoveAt(0);
                continue;
            }
            var body = _rx.GetRange(5, length).ToArray();
            _rx.RemoveRange(0, length + 7);
            return body;
        }
    }

    /// <summary>The 20 digits of an Amusement IC card's S_PAD0 block, or null when it is not one.</summary>
    /// <summary>A non-Amusement-IC FeliCa card's access code: "0008" then its IDm in decimal (low 16 digits), like
    /// the arcade's own handling of plain FeliCa cards. The IDm is fixed per card, so the code is too.</summary>
    internal static string FelicaAccessCode(ReadOnlySpan<byte> idm) =>
        "0008" + (System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(idm) % 10_000_000_000_000_000UL).ToString("D16", System.Globalization.CultureInfo.InvariantCulture);

    internal static string? DecodeAccessCode(ReadOnlySpan<byte> block)
    {
        var hex = Unscramble(block);
        return hex.All(char.IsAsciiDigit) ? hex : null;
    }

    /// <summary>S_PAD0 with the fixed substitution and rotation undone, bytes 6-15 as hex.</summary>
    internal static string Unscramble(ReadOnlySpan<byte> block)
    {
        var marker = Inverse[8][block[15]];
        Span<byte> digits = stackalloc byte[15];
        for (var i = 0; i < 15; i++)
            digits[i] = Inverse[8][block[i]];
        var firstRow = ((marker & 7) + 5 * ((marker >> 4) + 6)) & 7;
        Span<byte> rotated = stackalloc byte[15];
        for (var round = 0; round < (marker >> 4) + 7; round++)
        {
            // The first 120 bits rotated right by five, then the row's substitution undone.
            for (var i = 0; i < 15; i++)
                rotated[i] = (byte)(((digits[(i + 14) % 15] & 0x1F) << 3) | (digits[i] >> 5));
            var row = Inverse[(firstRow + 3 * round) & 7];
            for (var i = 0; i < 15; i++)
                digits[i] = row[rotated[i]];
        }
        return Convert.ToHexStringLower([.. digits[6..], marker]);
    }

    // Amusement IC substitution tables, from Bananatools common/iccard/aic.c (Unlicense), inverted.
    private static readonly byte[][] Inverse = [.. new[]
    {
        "afa863a924c0f1bee7b3ac1685b9116f103132aeb17823d2a2caf92b45b83c62" +
        "1a6d828c00d9e27a46192acc13a7e4b7849b8efffb8b03893029d38701bf35da" +
        "595ccd097f7041816c5f53c272d4794895b45b39449dfd5171f6d7d52d9fed33" +
        "eaaa5a176ababde99cce4d7c183b0dee0c80a10a8fb56bf73fd14725c636e87d" +
        "7b3ef39975051ce0cf34bb9eeb91ad268dc76608e6584014a6c5fa12ecc4f021" +
        "8a86d6e106b660742ee3fe272f5ef4b2682856ef9a6122a3c90b02964fdbe590" +
        "4a4c92cb9869d057640e3750abbcde7607c83d49fc7794f8c197653a4b836e73" +
        "881e5d045467df15b0c3932c38ddf5a4550f4e1da01f20a5dc43f2d87e521b42",
        "034bb897b78f0d71dc49a790ffa09df8235f206c11f9698eefcbf014df1b7ac6" +
        "365bc593b62835b23bd1ecf39f80642505cf54af463f9606e510fbaade624151" +
        "59e729b54d3df2376ae8168b5ca81e57e209eb32c92eb4f1a476d3c1a5706012" +
        "b1ea66e14a92a16d3af4d56fdad80a5818632ba35d67776b39c3db4c02bacebb" +
        "5501178527e43072c88dfc7819b9432d089b1ad9cd26fa82cc7f75799e65feed" +
        "91c731d0522a488474dd7de9ae6e3347d6500c53a6bd22ac8a04894240b3455a" +
        "44e6a91dc481e3151f5687d43e0f95d7e094ab246807a2987beef5b088c0389c" +
        "995eadd23c2c21ca8c7e1c61c2347c2f0b839a4fbe4ebc731300f60e86bffdf7",
        "4107938a40ff0e2f54fcacd41eb0c889df00644ff3cb2cc08f6e17bf95992a0d" +
        "51ad4bcaf76955384cc668c3a31f833e0b70c7b24ecffe4dfd8bb496cef9f1d3" +
        "4360aed5b3db4ab9e5ea6a485da787dab8062d94c1662426b19a25085c59a6af" +
        "279288f2ed1b1c11d22216765667149fee5fdc5ba446dd1033297f5ac9978485" +
        "42bcab773ca1c2aa374961359c8619575ee6e2a0046dd1a89dec02bdd847621a" +
        "057d013f186f7544e47af6a9e872f46bfb7eeb3652de79238de77163986cd9e9" +
        "3b13900378742081ba3432fa7b31d63d300ae3128e0f1dbba573538280b5d7e1" +
        "3a2bd0e021becd1565b6efcc91f50cc42e9e58f0c59b3909a27c45b7288cf850",
        "76cd167fe96b953a4ebb6eccd2b369a972afc782386fbc37a62836bdc3cf8546" +
        "0a996397835688a10264ac795565ffc2ef7a592b1ce08c8f5ae4b49ffcf74547" +
        "4aeac00debc878c96703053114ded373fa1fb6501304b77b491af9174d4f8620" +
        "c1fda0a548e13c60f20b300f4cee8d6dbe8ec6f6d808941b2ab59ea293f522a8" +
        "3426a77cec3f0e3bb2f429ce2e428132255f66db7dd7e72d436a5b19ad3e9bc5" +
        "ab84c46c33dafb8a1154fe574b3d7e09a39140bf68e5b9f396f851ca9ab098ae" +
        "1e9c5ee8003912dc0c108b5dd62c27d5618753ba23712f1d74899ddd3515d044" +
        "b1cbf06258a477e318d4e680d1aa90700124f121d90675b8415c92dfed07e252",
        "aa94997492d61c4647792f567af7b50ac906d7fa4011a5ff1fe8008cddb7426e" +
        "35f0bec21dcab68ee2444e9f51818b4c5d5938d38f25b30931ad0b6b0e50bbd8" +
        "9688de49eab44a9a306d2c0fcdf67e4f52d9fb28076319a4ee01f8ebd2f53d0d" +
        "915b67b857f32be668167b6f65c376e33c2e413ecf54e117a7452d5afcc682ef" +
        "cb78ac34ba712722f2123f1a24a8c19ec718e45ffe6cafc837c577bd02297dfd" +
        "5e83e9bf2a5c73e5dae7ec806a03583b2113d1537093bca110f4648587b061b1" +
        "f14362c4f9a2aed40486df26d0ab361e4be06090cc98953a9c9b151b338d4d23" +
        "9d84ceb205a60cb91448d5a375087ced7fdc8966a9c0397220978aa05569db32",
        "de5a1b693c42a3514038f117281cb8ace89945a01268ce15c9476dc8464e1ea6" +
        "11f83e31fae62dfd32149c01b1ed5771e330cf0ee7cc374a78ab1d96ea258520" +
        "494d7552eeefaf5433f9099e81e1732af23d2213928bf0c0840da804dc8dbb2c" +
        "9403f5d1d02e5deb5e626f21b091fecb0aecb72f3424d6e96682c6191fd9c1a7" +
        "f688028707ddd867c5b929a4c265d353aa3b79e072d7061a58937e0c906e740f" +
        "4c0be46c43d24136bddb35595fa99f5580398ef3d5e563c377a25b7b7faebaa1" +
        "10df4b2b9b16bc00c718fb64fff4f7be0556cd084f6a9a767ab595ca507d7c6b" +
        "a5c43a8a27dab66123867048979dfc8f5c44b2ad83bf26d4b36098e23f8cb489",
        "192e5d7a5b7c7e39ef8b2fcc861bc28c20fb595f21cd9f94a70bba0e477ba506" +
        "b7d8c926f09d68f25e123a65b05ce222998210f5445074a1f942a8254dea083e" +
        "9692c42da22334a9456b797fc84c43672904fab51e05c6b4af1dbbf730edecab" +
        "40e098e94b11871518beee78b1025790328e61cb3ce6d77531b95436e1dd6c97" +
        "62ac41899c60f663bc147d77d50995df174a0c2b5238feb633a451736d4fb3bf" +
        "71eb693f13001c6f9b35caa32a768d800116033de583708f5a5888f3e30fc307" +
        "46ff49fde8ce85d1dcf1b8d36ed4a0ad72dae73b84f8d228dec11a64910ae4c5" +
        "246ad653c7812cc093d90da6dbaecff455661f37fcbd48aa4e56279ed08ab29a",
        "54d94250b874ab32a624486ff07ed730b46d06a288d659394c2caf6ea82b665c" +
        "b91ce75319568a11d8615f0703dab5b008d0274500c3f5b1796bc45b21e2553d" +
        "a0fe319a360feccbbb72291af976876aaec952b7eb7bf305940401c6a1f437e3" +
        "fbc14fba9e80282f5af6913ecf41adbeb6339bfccec068ee3f51bf4ed249a9f7" +
        "8f86c82a6738e44dc72e637fefdf97aa5d620b70d1e6139992f8d3123c6484a7" +
        "0ab29cea1bcc5e431ecd8d93e1713bf2a323e9c2dd988b73965722350ea5ac0c" +
        "d49f09db3a1660e589852d771d8120c57aedca1483fa1f2618479d02e05810fd" +
        "2575bc46dea4154078344a17d50d6965dc4b7c95e88eff7d908c826cb3bd44f1",
        "c30bb81500a43dd9fd16e90820e68dc4473825935eaaec2a106e58952653041e" +
        "929e2f8bbd0a69a93b41f0d0da6aa1711363ef9094b0ebe7dc73b9787ae4c76d" +
        "7fa3ac8550f391ea36fa9b8ef7aec1431cc0ca8f4ea23112742c9df1ad3f68bb" +
        "359a7c03fb092327d44d17de4cee769ca0e175db5b11a721af02424b83d3ce9f" +
        "cdcc302b5222cb597d14f9b17054e0815a1d0e4af484ed961ad7c982892d8733" +
        "e25c513a1bf6e5d8320d5f7288d6b7c6dd1f803764b57bdfffd240fc6005b666" +
        "61c82899bca53419f8fe2448d10c55626b86b3ba8a2e6fa6676501e8183e7e77" +
        "298cf2076ca8794f444606c2ab0fb4b2be98d549e3f5cf975dbf573c39c54556",
    }.Select(static hex =>
    {
        var row = Convert.FromHexString(hex);
        var inverse = new byte[256];
        for (var i = 0; i < 256; i++)
            inverse[row[i]] = (byte)i;
        return inverse;
    })];
}
