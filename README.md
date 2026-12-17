# AutoParry – Elden Ring Nightreign

Tool tự động parry cho **Elden Ring Nightreign**. Tool đọc bộ nhớ game để biết kẻ địch đang ra đòn nào, so với khung parry trích từ file game, rồi bấm phím Skill đúng thời điểm.

> ⚠️ **Chỉ dùng khi chơi OFFLINE (tắt Easy Anti-Cheat).** Khi EAC bật, tool không đọc được game. Dùng tool trong chế độ online có thể bị khóa tài khoản. Bạn tự chịu trách nhiệm khi sử dụng.

## Tải về

Tải bản chạy được (Windows x64) ở mục [Releases](https://github.com/davik30062005/NightreignParry/releases/latest), giải nén cả thư mục rồi chạy `AutoParry.exe` sau khi đã vào game.

## Cách dùng

- Đặt khiên parry được (khiên nhỏ `30xxxxxx` / khiên vừa `31xxxxxx`) vào **ô tay trái 1**.
- Gán phím Skill trong game vào phím **Q** (hoặc đổi `parry_scancode` trong `config.json`).
- Cửa sổ game phải ở trên cùng thì tool mới bấm phím.
- Mặc định tool **chỉ parry kẻ địch đang lock-on** và đứng gần (xem `max_parry_distance`).

### Phím tắt

| Phím | Chức năng |
|---|---|
| `F10` | Bật / tắt |
| `F5` | Đổi hồ sơ khiên (Buckler, khiên vừa, Golden Parry, Carian Retaliation) |
| `F6` / `F7` | Bấm muộn / sớm hơn 5 ms (áp dụng mọi đòn) |
| `Shift+F6` / `Shift+F7` | Chỉnh riêng đòn vừa parry −/+10 ms (lưu vào `per_attack_offsets.json`) |
| `F9` | Quét lại bộ nhớ |

Chạy với tham số `--dry` để chỉ ghi log mà không bấm phím.

### Log

Log hiện trong cửa sổ và được ghi vào `autoparry.log`:
- `ra don ...` – quái bắt đầu một đòn parry được
- `PARRY: ...` – tool đã bấm (kèm khoảng cách `cach X.Xm`)
- `khong bam (...)` – lý do không bấm (ví dụ không cầm khiên ở ô trái 1)

## Cấu hình (`config.json`)

| Mục | Ý nghĩa |
|---|---|
| `lock_on_only` | `true` = chỉ parry kẻ địch đang lock-on; `false` = parry mọi kẻ địch |
| `max_parry_distance` | Khoảng cách tối đa (mét) để parry; `0` = không giới hạn |
| `require_parry_shield` | Chỉ parry khi đang cầm khiên |
| `left_slot_fixed` | `1` = chỉ xét ô trái 1; `2`/`3` = ô khác; `0` = ô trái bất kỳ |
| `no_parry_weapons` | Danh sách ID khiên không có kỹ năng Parry |
| `profiles[].lead_ms` | Bấm sớm bao nhiêu ms so với khung parry, theo từng loại khiên |
| `list_poll_ms` | Chu kỳ đọc danh sách kẻ địch (mặc định 5 ms) |

Các offset (`chr_list_static`, `player_off`, ...) chỉ đúng với phiên bản game hiện tại. Nếu game cập nhật mà tool không đọc được, nó tự chuyển sang quét heap (chậm hơn).

## Cấu trúc dự án

| Thư mục / file | Mô tả |
|---|---|
| `AutoParry/` | Chương trình chính (C#, .NET 10) |
| `boss_attacks.json` | Khung parry và khung gây sát thương của 126 loại nhân vật, trích từ file game |
| `TaeExtract/` | Trích `boss_attacks.json` từ `chr/cXXXX.anibnd.dcx` (cần thư viện của [Smithbox](https://github.com/vawser/Smithbox)) |
| `MemScan/`, `PtrScan/`, `LockProbe/` | Công cụ dò địa chỉ anim ID, danh sách nhân vật, offset lock-on và tọa độ |
| `*.py` | Script phụ để phân tích cấu trúc bộ nhớ (chỉ đọc) |
| `dict/` | Danh sách đường dẫn file trong game, dùng khi giải nén |
| `Release/` | Config và hướng dẫn đi kèm bản phát hành |

Tất cả công cụ chỉ **đọc** bộ nhớ game; AutoParry gửi phím bằng `SendInput`.

## Build

> **Lưu ý:** nút *Code → Download ZIP* chỉ tải mã nguồn, **không có `AutoParry.exe`**. Muốn dùng ngay thì tải ở mục [Releases](https://github.com/davik30062005/NightreignParry/releases/latest); muốn tự build thì làm như dưới đây.

Cần [.NET 10 SDK](https://dotnet.microsoft.com/download). Chạy `build.bat` (hoặc lệnh dưới), exe sẽ nằm trong `Release\` cạnh `config.json` và `boss_attacks.json`, rồi chạy `AutoParry.bat`:

```powershell
dotnet publish AutoParry -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o Release
```

Nếu tool báo lỗi, cửa sổ sẽ dừng lại và lỗi cũng được ghi vào `Release\autoparry.log`. Lỗi `OpenProcess loi 5` nghĩa là game đang bật Easy Anti-Cheat hoặc chạy bằng quyền Administrator (chạy `AutoParry.bat` bằng *Run as administrator*).

### Tạo lại `boss_attacks.json` (TaeExtract)

`TaeExtract` cần thư viện và dữ liệu của [Smithbox](https://github.com/vawser/Smithbox) (thư mục `Libs` và `Assets`). Đặt đường dẫn bằng biến môi trường:

| Biến | Mặc định |
|---|---|
| `SMITHBOX_DIR` | `../GameTextExtract/Smithbox` (cạnh thư mục repo) |
| `NIGHTREIGN_GAME` | `C:\Program Files (x86)\Steam\steamapps\common\ELDEN RING NIGHTREIGN\Game` |

```powershell
$env:SMITHBOX_DIR = "D:\Smithbox"
dotnet run --project TaeExtract
```

Kết quả được ghi vào `boss_attacks.json` ở thư mục gốc repo (hoặc truyền đường dẫn khác làm tham số đầu tiên). `MemScan` tự tìm `boss_attacks.json` ở thư mục cha gần nhất.

## Đóng góp

Dự án còn nhiều chỗ chưa hoàn thiện, mọi đóng góp đều được chào đón!

- **Báo lỗi / đề xuất:** mở [Issue](https://github.com/davik30062005/NightreignParry/issues). Nếu được, hãy đính kèm đoạn `autoparry.log`, tên boss / mã nhân vật (`cXXXX`) và loại khiên đang dùng.
- **Gửi code:** fork repo, tạo nhánh mới, commit thay đổi rồi mở Pull Request mô tả ngắn bạn đã sửa gì và đã thử như thế nào.

Những việc đang cần giúp:

- Cập nhật offset trong `config.json` khi game có bản vá mới (dùng `PtrScan`, `LockProbe`, `MemScan` để dò lại).
- Kiểm tra và tinh chỉnh `lead_ms` cho từng loại khiên, cũng như các đòn parry bị sớm / muộn.
- Bổ sung hoặc sửa dữ liệu trong `boss_attacks.json` cho các boss chưa có / sai khung parry.
- Giảm việc quét heap khi không đọc được danh sách nhân vật tĩnh.
- Viết hướng dẫn bằng tiếng Anh.

Lưu ý: không đóng góp tính năng giúp vượt Easy Anti-Cheat hoặc dùng trong chế độ online.

## Giấy phép

Phát hành theo giấy phép [MIT](LICENSE).
