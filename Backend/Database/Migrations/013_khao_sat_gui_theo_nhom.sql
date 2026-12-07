-- Ghi lại mỗi lần gửi khảo sát cho nhóm khách nào (ma_nhom_kh NULL là tất cả khách) vào KHAO_SAT_GUI, để khách vào nhóm sau ngày gửi (đổi giới tính, ngày sinh, sở thích, tăng chi tiêu, tài khoản mới) vẫn nhận khảo sát còn hạn. Chạy lại được.
CREATE TABLE IF NOT EXISTS KHAO_SAT_GUI (
    ma_gui        INT AUTO_INCREMENT PRIMARY KEY,
    ma_khao_sat   INT      NOT NULL,
    ma_nhom_kh    INT      NULL,
    ngay_gui      DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT FK_KSG_KS  FOREIGN KEY (ma_khao_sat) REFERENCES KHAO_SAT(ma_khao_sat),
    CONSTRAINT FK_KSG_NKH FOREIGN KEY (ma_nhom_kh)  REFERENCES NHOM_KHACH_HANG(ma_nhom_kh) ON DELETE CASCADE
);
