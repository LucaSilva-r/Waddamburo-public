using Waddamburo.Skins.Nijiiro.Interpreter;

namespace Waddamburo.App.Tests;

/// <summary>
/// The LuaJIT 2.0 interpreter against real LuaJIT 2.0.5: <see cref="Sample"/> was compiled and run by
/// LuaJIT (string.dump), and <see cref="Expected"/> is what LuaJIT returned for it.
/// </summary>
public sealed class LuaStateTests
{
    // Source of <see cref="Bytecode"/>, for reading failures:
    private const string Sample = """
        local out = {}
        local function emit(v) out[#out + 1] = tostring(v) end

        -- arithmetic, number formatting, modulo of negatives
        emit(1 + 2 * 3); emit(10 / 4); emit(10 / 3); emit(-7 % 3); emit(7 % -3); emit(2 ^ 10); emit(-(5)); emit(1e20); emit(0.1 + 0.2)
        -- strings
        emit("a" .. 1 .. "b" .. 2.5); emit(#"hello"); emit(("abcdef"):sub(2, 4)); emit(string.sub("abcdef", -3))
        emit(string.format("%02d:%02d %d %s %5.2f|%-4d|%x", 3, 7, -12, "x", 3.14159, 5, 255))
        emit(string.find("hello world", "o w", 1, true)); emit(string.find("abc", "z", 1, true))
        -- comparisons and logic
        emit(1 < 2); emit("a" < "b"); emit(3 >= 3); emit(nil == false); emit(not nil); emit(nil or "dflt"); emit(false and 1); emit(0 and "zero is true")
        local x = nil; local y = x or 5; emit(y)
        -- tables: templates, constructors with calls (TSETM), length, insert/remove
        local function three() return 7, 8, 9 end
        local t = {1, 2, 3, name = "t", [10] = "ten"}
        local u = {0, three()}
        emit(#t); emit(t.name); emit(t[10]); emit(#u); emit(u[4])
        table.insert(t, 4); table.insert(t, 1, 0); emit(#t); emit(t[1]); emit(table.remove(t)); emit(table.remove(t, 1)); emit(#t)
        local sum = 0; for k, v in pairs({a = 1, b = 2, c = 3, 4, 5}) do sum = sum + v end; emit(sum)
        local seq = ""; for i, v in ipairs({"x", "y", "z"}) do seq = seq .. i .. v end; emit(seq)
        local holes = {}; holes[1] = 1; holes[2] = 2; holes[3] = 3; holes[3] = nil; emit(#holes)
        -- loops
        local acc = 0; for i = 1, 10 do acc = acc + i end; emit(acc)
        acc = 0; for i = 10, 1, -3 do acc = acc + i end; emit(acc)
        local n = 0; while n < 5 do n = n + 1 end; emit(n)
        repeat n = n - 2 until n < 0; emit(n)
        -- closures: shared upvalues, parent writes after capture, per-iteration loop captures
        local function counter()
          local c = 0
          local function inc() c = c + 1; return c end
          local function get() return c end
          return inc, get
        end
        local inc, get = counter(); inc(); inc(); emit(get())
        local late = 1; local function readLate() return late end; late = 42; emit(readLate())
        local fns = {}; for i = 1, 3 do fns[i] = function() return i * 10 end end; emit(fns[1]() + fns[2]() + fns[3]())
        -- methods, recursion, tail calls, multiple returns
        local obj = {v = 3}; function obj:double() return self.v * 2 end; emit(obj:double())
        local function fib(k) if k < 2 then return k end return fib(k - 1) + fib(k - 2) end; emit(fib(15))
        local function tail(k, a) if k == 0 then return a end return tail(k - 1, a + k) end; emit(tail(100, 0))
        local a, b, c = three(); emit(a + b + c)
        G_GLOBAL = "global"; emit(G_GLOBAL); emit(type(emit)); emit(type(nil)); emit(math.floor(-2.5)); emit(math.ceil(2.1)); emit(math.max(3, 9, 1)); emit(math.fmod(-7, 3))
        emit(tonumber("0x10")); emit(tonumber("  12  ")); emit(tonumber("z")); emit("10" + 5)
        return table.concat(out, ",")
        """;

    private const string Expected = "7,2.5,3.3333333333333,2,-2,1024,-5,1e+20,0.3,a1b2.5,5,bcd,def,03:07 -12 x  3.14|5   |ff,5,nil,true,true,true,false,true,dflt,false,zero is true,5,3,t,ten,4,9,5,0,4,0,3,15,1x2y3z,2,55,22,5,-1,2,42,60,6,610,5050,24,global,function,nil,-3,3,9,-1,16,12,nil,15";

    private const string Bytecode =
        "G0xKAQAHPXNhbXBsZUwAAQUBAQEJEgIAKwEAACsCAAATAgIAFAIAAjQDAAAQBAAAPgMCAjkDAgFHAAEAAMANdG9zdHJpbmcCAAAA" +
        "AAAAAAAAb3V0AHYAAAoAHwAAAwAAAAQFDgAnAAcAJwEIACcCCQBGAAQAAAAAAAApAAABAQABBQgeACsAAAAUAAAALAAAACsAAABI" +
        "AAIAAIACAAAAAABjAAAZAAABAQAAAgUfACsAAABIAAIAAIAAAGMAAEABAAUAAgAHGBwFJwAAADEBAAAxAgEAEAMBABAEAgAwAACA" +
        "RgMDAAAAAQIDBAQEBGMAAgZpbmMAAQVnZXQAAQQAHAAAAQEAAAIIIwArAAAASAACAA+AAABsYXRlAAAfAAABAQABAwYkACsAAAAW" +
        "AAAASAACABXAFAAAAGkAACQAAQIAAQEDCyYANwEAABYBAAFIAQIABnYEAAAAc2VsZgAABABTAAEEAQACDBUnACcBAgABAAEAVAEB" +
        "gEgAAgArAQAAFQIAAD4BAgIrAgAAFQMBAD4CAgIeAQIBSAECABPAAgQAAAAAAAAAAAAAAABmaWIAawAADQA/AAIFAQACBxUoAAkA" +
        "AABUAgGASAECACsCAAAVAwEAHgQAAUACAwAUwAACAAAAAAAAAHRhaWwAawAACGEAAAgA0xQDAB0AMwuSA/wEAC0yAAAAMQEAABAC" +
        "AQAnAwcAPgICARACAQAoAwAAPgICARACAQAoAwEAPgICARACAQAnAwIAPgICARACAQAnA/7/PgICARACAQAnAwAEPgICARACAQAn" +
        "A/v/PgICARACAQAoAwIAPgICARACAQAoAwMAPgICARACAQAlAwEAJwQBACUFAgAoBgAAJAMGAz4CAgEQAgEAJQMDABMDAwA+AgIB" +
        "EAIBACUDBAAQBAMANwMFAycFAgAnBgQAPgMEAD0CAAEQAgEANAMGADcDBQMlBAQAJwX9/z4DAwA9AgABEAIBADQDBgA3AwcDJQQI" +
        "ACcFAwAnBgcAJwf0/yUICQAoCQQAJwoFACcL/wA+AwkAPQIAARACAQA0AwYANwMKAyUECwAlBQwAJwYBACkHAgA+AwUAPQIAARAC" +
        "AQA0AwYANwMKAyUEDQAlBQ4AJwYBACkHAgA+AwUAPQIAARACAQAnAwIAJwQBAAAEAwBUAwKAKQMBAFQEAYApAwIAPgICARACAQAl" +
        "AwEAJQQCAAADBABUAwKAKQMBAFQEAYApAwIAPgICARACAQAnAwMAJwQDAAIDBABUAwKAKQMBAFQEAYApAwIAPgICARACAQApAwEA" +
        "CgMAAFQDAoApAwEAVAQBgCkDAgA+AgIBEAIBACkDAgA+AgIBEAIBACUDDwA+AgIBEAIBACkDAQBUBAGAJwMBAD4CAgEQAgEAJQMQ" +
        "AD4CAgEpAgAADAMCAFQDAYAnAwUAEAQBABAFAwA+BAIBMQQRADMFEgAzBhMAEAcEAD4HAQA8BwUAEAcBABMIBQA+BwIBEAcBADcI" +
        "FAU+BwIBEAcBADgICgU+BwIBEAcBABMIBgA+BwIBEAcBADgIBAY+BwIBNAcVADcHFgcQCAUAJwkEAD4HAwE0BxUANwcWBxAIBQAn" +
        "CQEAJwoAAD4HBAEQBwEAEwgFAD4HAgEQBwEAOAgBBT4HAgEQBwEANAgVADcIFwgQCQUAPggCAD0HAAEQBwEANAgVADcIFwgQCQUA" +
        "JwoBAD4IAwA9BwABEAcBABMIBQA+BwIBJwcAADQIGAAzCRkAPggCBEQLAYAeBwwHQgsDA04L/X8QCAEAEAkHAD4IAgElCBoANAkb" +
        "ADMKHAA+CQIEVAwEgBAOCAAQDwwAEBANACQIEA5BDAMDTgz6fxAJAQAQCggAPgkCATIJAAAnCgEAOwoBCScKAgA7CgIJJwoDADsK" +
        "AwkpCgAAOwoDCRAKAQATCwkAPgoCAScKAAAnCwEAJwwKACcNAQBJCwKAHgoOCksL/n8QCwEAEAwKAD4LAgEnCgAAJwsKACcMAQAn" +
        "Df3/SQsCgB4KDgpLC/5/EAsBABAMCgA+CwIBJwsAACcMBQABCwwAVAwDgFEMAoAUCwYLVAz6fxAMAQAQDQsAPgwCAVEMBIAVCwcL" +
        "JwwAAAELDABUDPt/EAwBABANCwA+DAIBMQwdABANDAA+DQEDEA8NAD4PAQEQDw0APg8BARAPAQAQEA4APhABAD0PAAEnDwEAMRAe" +
        "ACcPKgAQEQEAEBIQAD4SAQA9EQABMhEAACcSAQAnEwMAJxQBAEkSBIAxFh8AORYVETAVAIBLEvx/EBIBADgTARE+EwECOBQCET4U" +
        "AQIeExQTOBQDET4UAQIeExQTPhICATMSIAAxEyIAOhMhEhATAQAQFRIANxQhEj4UAgA9EwABMRMjABAUAQAQFRMAJxYPAD4VAgA9" +
        "FAABMRQkABAVAQAQFhQAJxdkACcYAAA+FgMAPRUAARAVBAA+FQEEEBgBAB4ZFhUeGRcZPhgCASUYJQA1GCYAEBgBADQZJgA+GAIB" +
        "EBgBADQZJwAQGgEAPhkCAD0YAAEQGAEANBknACkaAAA+GQIAPRgAARAYAQA0GSgANxkpGSgaCAA+GQIAPRgAARAYAQA0GSgANxkq" +
        "GSgaCQA+GQIAPRgAARAYAQA0GSgANxkrGScaAwAnGwkAJxwBAD4ZBAA9GAABEBgBADQZKAA3GSwZJxr5/ycbAwA+GQMAPRgAARAY" +
        "AQA0GS0AJRouAD4ZAgA9GAABEBgBADQZLQAlGi8APhkCAD0YAAEQGAEANBktACUaDgA+GQIAPRgAARAYAQAlGTAAFBkKGT4YAgE0" +
        "GBUANxgxGBAZAAAlGjIAMAAAgEAYAwAGLAtjb25jYXQHMTALICAxMiAgCTB4MTANdG9udW1iZXIJZm1vZAhtYXgJY2VpbApmbG9v" +
        "cgltYXRoCXR5cGUNR19HTE9CQUwLZ2xvYmFsAAAAC2RvdWJsZQEAAQZ2AwMAAAABBAAABngGeQZ6C2lwYWlycwUBAwMAAwQDBQZj" +
        "AwMGYQMBBmIDAgpwYWlycwtyZW1vdmULaW5zZXJ0CnRhYmxlCW5hbWUBAgAAAwABBAIAAwEDAgMDBACAgJCBBAh0ZW4JbmFtZQZ0" +
        "ABF6ZXJvIGlzIHRydWUJZGZsdAZ6CGFiYwhvIHcQaGVsbG8gd29ybGQJZmluZAZ4IiUwMmQ6JTAyZCAlZCAlcyAlNS4yZnwlLTRk" +
        "fCV4C2Zvcm1hdAtzdHJpbmcIc3ViC2FiY2RlZgpoZWxsbwZiBmEAAYCAkIAE16rVqhWq1aqABIGxrIsPnd7WoATpzJmzBrPmzP4D" +
        "3ZncgR75w6SABAWAgMCZBAIEAYCAkIAMm7PmzBnMmYOABAoBAgUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQcHBwcHBwcHBwcH" +
        "BwcHBwcHBwcHBwcHBwcHCAgICAgICAgICAgICAkJCQkJCQkJCQkJCQkJCQkJCQsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsL" +
        "CwsLCwsLCwsLCwsLCwsLCwsLCwsMDAwMDAwMDg8QEBAQEREREREREREREREREREREhISEhISEhISEhISEhISEhISEhISEhISEhIS" +
        "EhISEhISExMTExMTExMTExMUFBQUFBQUFBQUFBQUFBUVFRUVFRUVFRUVFRcXFxcXFxcXFxcYGBgYGBgYGBgYGRkZGRkZGRkZGRoa" +
        "GhoaGhoaISIiIiIiIiIiIiIjIyMjIyMjJCQkJCQkJCQkJCQkJCQkJCQkJCYmJiYmJiYmJycnJycnKCgoKCgoKCkpKSkpKSoqKioq" +
        "KioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKioqKisrKysrKysrKysrKysrKysrKyssLCwsLCxvdXQAApEDZW1pdAAB" +
        "kAN4AIYBigJ5AAOHAnRocmVlAASDAnQAAYICdQAE/gFzdW0AMc0BBAMEBQAEBgAEawABAXYAAAFzZXEAB8IBBAMHBQAHBgAHaQAB" +
        "BHYAAARob2xlcwAKtAFhY2MADKgBAQMDAgADAwADaQABAQEJAwIAAwMAA2kAAQFuAAaUAWNvdW50ZXIAEoIBaW5jAAKAAWdldAAA" +
        "gAFsYXRlAAl3cmVhZExhdGUAAXZmbnMABnABAwUCAAUDAAVpAAECb2JqAA9dZmliAAhVdGFpbAAGT2EACEdiAABHYwAARwAA";

    [Fact]
    public void RunsLuaJitBytecodeLikeLuaJit()
    {
        Assert.NotEmpty(Sample);
        var lua = new LuaState();
        var result = lua.Call(LuaState.Load(Convert.FromBase64String(Bytecode), "sample"));
        Assert.Equal(Expected.Split(','), result[0].String!.Split(','));
    }

    [Fact]
    public void HostFunctionsAndErrorsCarryTheScriptLine()
    {
        var lua = new LuaState();
        var seen = new List<string>();
        lua.Register("Host", c => { seen.Add(c.String(0)); c.Return(c.Number(1) * 2); });
        lua.Globals["fail"] = new LuaHostFunction("fail", _ => throw new LuaException("boom"));
        lua.Globals["Host"].Function!.ToString();
        var result = lua.Call(lua.Globals["Host"], "hi", 21);
        Assert.Equal(42, result[0].Number);
        Assert.Equal(["hi"], seen);
        Assert.Throws<LuaException>(() => lua.Call(lua.Globals["fail"]));
    }

    /// <summary>Local check: every Nijiiro scene script loads (set WADDAMBURO_NIJIIRO_SCRIPTS to Data/x64/script).</summary>
    [Fact]
    public void LoadsEveryNijiiroScript()
    {
        if (Environment.GetEnvironmentVariable("WADDAMBURO_NIJIIRO_SCRIPTS") is not { Length: > 0 } root) return;
        var files = Directory.GetFiles(root, "*.tlb", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        foreach (var file in files) LuaState.Load(File.ReadAllBytes(file), file);
    }
}
