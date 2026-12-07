-- Mỗi chương trình khuyến mãi phải có đủ 3 loại ưu đãi: giảm theo sản phẩm (KM_THEO_SP), theo mức tiền hóa đơn (KM_THEO_DH) và mã voucher (KM_THEO_VOUCHER).
-- Bổ sung các loại còn thiếu cho 11 chương trình có sẵn (mã 1 đến 11), rồi đặt loai_khuyen_mai = 'theo_voucher' vì chương trình nào cũng có mã voucher. Chạy lại được.
SET SQL_SAFE_UPDATES = 0;

-- Giảm theo sản phẩm cho các chương trình trước đây chỉ giảm cấp đơn hoặc chỉ có voucher.
INSERT IGNORE INTO KM_THEO_SP (ma_ctkm, ma_san_pham, phan_tram_giam) VALUES
 (2, 20, 10.00), (2, 36, 10.00),   -- Đơn từ 2 triệu giảm thêm: áo khoác gió, bộ đồ nỉ nam
 (3, 47, 8.00),  (3, 48, 8.00),    -- Tri ân hạng Vàng: vợt Yonex Astrox 99 Pro, Arcsaber 11 Pro
 (7, 38, 20.00), (7, 46, 20.00), (7, 29, 25.00), -- Black Friday: giày Hoka Clifton 9, Brooks Ghost 16, áo hoodie nỉ
 (8, 58, 5.00),  (8, 62, 5.00),    -- Đơn từ 1 triệu giảm nhẹ: balo 30L, mũ lưỡi trai
 (9, 25, 10.00), (9, 59, 10.00),   -- Chào bạn mới: thảm yoga, bình nước
 (10, 64, 10.00), (10, 61, 10.00), -- Sinh nhật thành viên: khăn microfiber, vớ cầu lông
 (11, 42, 7.00), (11, 44, 7.00);   -- Tri ân hạng Bạc: giày cầu lông Victor P9200, giày tennis Asics

-- Giảm theo mức tiền hóa đơn cho các chương trình chưa có mức nào.
INSERT IGNORE INTO KM_THEO_DH (ma_ctkm, muc_tien_don_hang, phan_tram_giam) VALUES
 (1, 3000000, 3.00),
 (3, 3000000, 8.00), (3, 6000000, 12.00),
 (4, 3000000, 5.00),
 (5, 800000, 5.00), (5, 1500000, 8.00),
 (6, 500000, 5.00),
 (9, 500000, 3.00),
 (10, 1000000, 5.00),
 (11, 2000000, 5.00), (11, 4000000, 8.00);

-- Mã voucher cho các chương trình chưa có mã.
INSERT IGNORE INTO KM_THEO_VOUCHER (ma_ctkm, ma_voucher, phan_tram_giam) VALUES
 (1, 'VOTTHANG9', 5.00),
 (2, 'DON2TR', 7.00),
 (4, 'GIAYCHAY8', 8.00),
 (5, 'GYMCOMBO', 10.00),
 (6, 'KHAITRUONG', 10.00),
 (7, 'BLACKFRIDAY', 15.00),
 (8, 'GIAMNHE1TR', 4.00),
 (11, 'TRIANBAC7', 7.00);

UPDATE CTKM SET loai_khuyen_mai = 'theo_voucher'
WHERE ma_ctkm BETWEEN 1 AND 11 AND EXISTS (SELECT 1 FROM KM_THEO_VOUCHER v WHERE v.ma_ctkm = CTKM.ma_ctkm);
