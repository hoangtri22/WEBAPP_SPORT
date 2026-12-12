-- Giới hạn tối đa 2 chương trình khuyến mãi CTKM trạng thái 'hoat_dong' diễn ra cùng một thời điểm (khớp ShopCommands.MaxConcurrentPromotions); chỉ thêm trigger, không sửa dữ liệu có sẵn. Chạy lại được.
DROP TRIGGER IF EXISTS trg_ctkm_gioi_han_bi;
DROP TRIGGER IF EXISTS trg_ctkm_gioi_han_bu;

DELIMITER $$

-- Chặn thêm CTKM đang hoạt động khi tại ngày bắt đầu của nó hoặc của chương trình khác trong khoảng đã có 2 chương trình chạy.
CREATE TRIGGER trg_ctkm_gioi_han_bi BEFORE INSERT ON CTKM FOR EACH ROW
BEGIN
    IF NEW.trang_thai = 'hoat_dong' AND (
        SELECT COALESCE(MAX((SELECT COUNT(*) FROM CTKM o
                             WHERE o.trang_thai = 'hoat_dong' AND o.ngay_bat_dau <= p.t AND o.ngay_ket_thuc >= p.t)), 0)
        FROM (SELECT NEW.ngay_bat_dau AS t
              UNION SELECT ngay_bat_dau FROM CTKM
              WHERE trang_thai = 'hoat_dong' AND ngay_bat_dau BETWEEN NEW.ngay_bat_dau AND NEW.ngay_ket_thuc) p
    ) >= 2 THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Chi duoc toi da 2 chuong trinh khuyen mai dien ra cung luc.';
    END IF;
END$$

-- Chặn sửa CTKM thành đang hoạt động hoặc đổi ngày khi làm vượt 2 chương trình cùng lúc; cập nhật cột khác (so_luot_da_dung) không bị chặn.
CREATE TRIGGER trg_ctkm_gioi_han_bu BEFORE UPDATE ON CTKM FOR EACH ROW
BEGIN
    IF NEW.trang_thai = 'hoat_dong'
       AND (OLD.trang_thai <> 'hoat_dong' OR NEW.ngay_bat_dau <> OLD.ngay_bat_dau OR NEW.ngay_ket_thuc <> OLD.ngay_ket_thuc)
       AND (
        SELECT COALESCE(MAX((SELECT COUNT(*) FROM CTKM o
                             WHERE o.trang_thai = 'hoat_dong' AND o.ma_ctkm <> NEW.ma_ctkm AND o.ngay_bat_dau <= p.t AND o.ngay_ket_thuc >= p.t)), 0)
        FROM (SELECT NEW.ngay_bat_dau AS t
              UNION SELECT ngay_bat_dau FROM CTKM
              WHERE trang_thai = 'hoat_dong' AND ma_ctkm <> NEW.ma_ctkm AND ngay_bat_dau BETWEEN NEW.ngay_bat_dau AND NEW.ngay_ket_thuc) p
    ) >= 2 THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Chi duoc toi da 2 chuong trinh khuyen mai dien ra cung luc.';
    END IF;
END$$

DELIMITER ;
