package dbe

import (
	"context"
	"database/sql"
	"fmt"
	"fs1/common/random"
	"fs1/common/sqflake"
	"fs1/common/zapper"
	"runtime"
	"time"

	"github.com/go-sql-driver/mysql"
)

type iExec interface {
	Exec(query string, args ...any) (sql.Result, error)
}

type IBatch interface {
	ModifySingle(query string, args ...any)
	ModifyN(rowsAffected int, query string, args ...any)
	Modify(query string, args ...any)
	Raise(err error)
	End() error
	EndSilently() error
	LastInsertId(index int) (int64, error)
}

type FConfig struct {
	Name               string
	DataSource         string
	MaxOpenConns       int
	MaxIdleConns       int
	MaxLifeTime        time.Duration
	MaxIdleTime        time.Duration
	BatchInTransaction bool
	SqflakeNodeId      int
}

type FTrans struct {
	tx  *sql.Tx
	err error
}

type FBatch struct {
	env   *FEnv
	err   error
	stmts []*fStmt
}

type FImmediate struct {
	env  *FEnv
	stmt *fStmt
	err  error
}

type FEnv struct {
	name              string
	db                *sql.DB
	batchInTrasaction bool
	batchIdGen        *sqflake.FGen
}

type fStmt struct {
	query  string
	args   []any
	rows   int
	result sql.Result
}

func New(config *FConfig) (*FEnv, error) {
	var db *sql.DB
	var err error
	if db, err = sql.Open("mysql", config.DataSource); err != nil {
		return nil, err
	}

	db.SetMaxOpenConns(config.MaxOpenConns)
	db.SetMaxIdleConns(config.MaxIdleConns)
	db.SetConnMaxLifetime(config.MaxLifeTime)
	db.SetConnMaxIdleTime(config.MaxIdleTime)

	zapper.Debug("Database setting",
		"Name", config.Name,
		"MaxOpenConns", config.MaxOpenConns,
		"MaxIdleConns", config.MaxIdleConns,
		"MaxLifeTime", config.MaxLifeTime,
		"MaxIdleTime", config.MaxIdleTime)

	if err = db.Ping(); err != nil {
		return nil, err
	}

	return &FEnv{
		name:              config.Name,
		db:                db,
		batchInTrasaction: config.BatchInTransaction,
		batchIdGen:        sqflake.NewGen(config.SqflakeNodeId),
	}, nil
}

func ToTime(nt *sql.NullTime) time.Time {
	if nt.Valid {
		return nt.Time
	}

	return time.Time{}
}

func IsUniqueViolationMySQL(err error) bool {
	myErr, ok := err.(*mysql.MySQLError)
	if !ok {
		return false
	}

	return myErr.Number == 1062
}

func NewRng(seed []byte) *random.FGen {
	return random.NewUnlockedWith(random.GenSeedFromBytes(seed[4:]))
}

func IsRngSeedZero(seed []byte) bool {
	seed1, seed2 := random.GenSeedFromBytes(seed[4:])
	return seed1 == 0 && seed2 == 0
}

func (this *FEnv) Cleanup() {
	this.db.Close()
}

func (this *FEnv) SetBatchInTransaction(on bool) {
	this.batchInTrasaction = on
}

func (this *FEnv) GetBatchInTransaction() bool {
	return this.batchInTrasaction
}

func (this *FEnv) Query(query string, args ...any) (*sql.Rows, error) {
	return this.db.Query(query, args...)
}

// QueryRowContext — context-aware variant. ctx 의 deadline/cancel 이 query 에 전파.
// /readyz 같은 bounded health check 가 driver default timeout 이전에 deadline 안에
// 끝나도록.
func (this *FEnv) QueryRowContext(ctx context.Context, query string, args ...any) *sql.Row {
	return this.db.QueryRowContext(ctx, query, args...)
}

func (this *FEnv) QueryRow(query string, args ...any) *sql.Row {
	return this.db.QueryRow(query, args...)
}

func (this *FEnv) ModifySingle(query string, args ...any) error {
	var res sql.Result
	return modifySingleWith(this.db, query, &res, args...)
}

func (this *FEnv) Modify(query string, args ...any) (int64, error) {
	count, _, err := modifyWith(this.db, query, args...)
	return count, err
}

func (this *FEnv) ModifyN(rowsAffected int, query string, args ...any) error {
	var res sql.Result
	return modifyNWith(this.db, rowsAffected, query, &res, args...)
}

func (this *FEnv) NewTrans() (IBatch, error) {
	return this.newTrans()
}

func (this *FEnv) newTrans() (*FTrans, error) {
	tx, err := this.db.Begin()
	if err != nil {
		return nil, err
	}

	return &FTrans{
		tx:  tx,
		err: nil,
	}, nil
}

func (this *FEnv) exec(stmt *fStmt) error {
	return stmt.exec(this.db)
}

func (this *FEnv) NewBatch() (IBatch, error) {
	return &FBatch{
		env: this,
	}, nil
}

func (this *FEnv) NewImmedate() IBatch {
	return &FImmediate{
		env: this,
	}
}

func (this *FTrans) ModifySingle(query string, args ...any) {
	if this.err != nil {
		return
	}

	this.err = txModifySingle(this.tx, query, args...)
}

// if rowsAffected is zero, no error check with the count
func (this *FTrans) ModifyN(rowsAffected int, query string, args ...any) {
	if this.err != nil {
		return
	}

	this.err = txModifyN(this.tx, rowsAffected, query, args...)
}

func (this *FTrans) Modify(query string, args ...any) {
	if this.err != nil {
		return
	}

	_, this.err = txModify(this.tx, query, args...)
}

func (this *FTrans) Raise(err error) {
	if this.err != nil {
		return
	}

	this.err = err
}

func (this *FTrans) End() error {
	if this.err != nil {
		if err := this.tx.Rollback(); err != nil {
			zapper.Warn("Rollback failed", "Error", err)
		}
		return this.err
	}

	this.err = this.tx.Commit()
	return this.err
}

func (this *FTrans) EndSilently() error {
	if this.err != nil {
		if err := this.tx.Rollback(); err != nil {
			return fmt.Errorf("rollback failed: %w : caused by %w", err, this.err)
		}
		return this.err
	}

	this.err = this.tx.Commit()
	return this.err
}

func (this *FTrans) exec(stmt *fStmt) {
	if this.err != nil {
		return
	}

	this.err = stmt.exec(this.tx)
}

func (this *FTrans) LastInsertId(index int) (int64, error) {
	return 0, fmt.Errorf("LastInsertId not supported in FTrans")
}

func (this *FBatch) ModifySingle(query string, args ...any) {
	this.stmts = append(this.stmts, &fStmt{
		query: query,
		args:  args,
		rows:  1,
	})
}

func (this *FBatch) ModifyN(rowsAffected int, query string, args ...any) {
	this.stmts = append(this.stmts, &fStmt{
		query: query,
		args:  args,
		rows:  rowsAffected * 2,
	})
}

func (this *FBatch) Modify(query string, args ...any) {
	this.stmts = append(this.stmts, &fStmt{
		query: query,
		args:  args,
		rows:  0,
	})
}

func (this *FBatch) Raise(err error) {
	this.err = err
}

func (this *FBatch) End() error {
	if this.err != nil {
		return this.err
	}

	if len(this.stmts) == 0 {
		// ?
		_, file, line, ok := runtime.Caller(1)
		if ok {
			zapper.Warn("Empty batch", "File", file, "Line", line)
		} else {
			zapper.Warn("Empty batch queries")
		}
		return nil
	}

	return this.endNonEmptyStmts()
}

func (this *FBatch) EndSilently() error {
	if this.err != nil {
		return this.err
	}

	if len(this.stmts) == 0 {
		return nil
	}

	return this.endNonEmptyStmts()
}

func (this *FBatch) endNonEmptyStmts() error {
	if len(this.stmts) == 1 {
		stmt := this.stmts[0]
		return this.env.exec(stmt)
	}

	if this.env.batchInTrasaction {
		return this.execInTrans()
	} else {
		return this.execNoTrans()
	}
}

func (this *FBatch) execNoTrans() error {
	for i, stmt := range this.stmts {
		err := this.env.exec(stmt)
		if err == nil {
			continue
		}

		// error

		if i == 0 {
			// no warning
			return err
		}
		// this is serious problem, report and fix manually
		id := this.env.batchIdGen.Next()
		zapper.Warn("Batch failed in the middle", "Id", id, "Total", len(this.stmts), "FailedAt", i+1)
		for j, stmt := range this.stmts {
			zapper.Warn("Batch statement", "BatchId", id,
				"At", j+1, "Query", stmt.query, "Args", fmt.Sprintf("%v", stmt.args))
		}
		return err
	}
	return nil
}

func (this *FBatch) execInTrans() error {
	trans, err := this.env.newTrans()
	if err != nil {
		return err
	}

	for _, stmt := range this.stmts {
		trans.exec(stmt)
	}

	return trans.End()
}

func (this *FBatch) LastInsertId(index int) (int64, error) {
	if index < 0 || index >= len(this.stmts) {
		return 0, fmt.Errorf("invalid index")
	}
	if this.stmts[index].result == nil {
		return 0, fmt.Errorf("no result available")
	}
	return this.stmts[index].result.LastInsertId()
}

func (this *FImmediate) ModifySingle(query string, args ...any) {
	if this.err != nil {
		return
	}
	if this.stmt != nil {
		this.err = fmt.Errorf("duplicate statement")
		return
	}

	this.stmt = &fStmt{
		query: query,
		args:  args,
		rows:  1,
	}
}

func (this *FImmediate) ModifyN(rowsAffected int, query string, args ...any) {
	if this.err != nil {
		return
	}
	if this.stmt != nil {
		this.err = fmt.Errorf("duplicate statement")
		return
	}

	this.stmt = &fStmt{
		query: query,
		args:  args,
		rows:  rowsAffected * 2,
	}
}

func (this *FImmediate) Modify(query string, args ...any) {
	if this.err != nil {
		return
	}
	if this.stmt != nil {
		this.err = fmt.Errorf("duplicate statement")
		return
	}

	this.stmt = &fStmt{
		query: query,
		args:  args,
		rows:  0,
	}
}

func (this *FImmediate) Raise(err error) {
	if this.err != nil {
		return
	}

	this.err = err
}

func (this *FImmediate) End() error {
	if this.err != nil {
		return this.err
	}

	if this.stmt == nil {
		return fmt.Errorf("no statement")
	}

	return this.env.exec(this.stmt)
}

func (this *FImmediate) EndSilently() error {
	if this.err != nil {
		return this.err
	}

	if this.stmt == nil {
		return nil
	}

	return this.env.exec(this.stmt)
}

func (this *FImmediate) LastInsertId(index int) (int64, error) {
	if this.stmt == nil || this.stmt.result == nil {
		return 0, fmt.Errorf("no result available")
	}
	return this.stmt.result.LastInsertId()
}

func (this *fStmt) exec(ctx iExec) error {
	var res sql.Result
	var err error

	switch this.rows {
	case 0:
		_, res, err = modifyWith(ctx, this.query, this.args...)
	case 1:
		err = modifySingleWith(ctx, this.query, &res, this.args...)
	default:
		err = modifyNWith(ctx, this.rows/2, this.query, &res, this.args...)
	}

	if err == nil {
		this.result = res
	}

	return err
}

func txModifySingle(tx *sql.Tx, query string, args ...any) error {
	var res sql.Result
	return modifySingleWith(tx, query, &res, args...)
}

func txModify(tx *sql.Tx, query string, args ...any) (int64, error) {
	count, _, err := modifyWith(tx, query, args...)
	return count, err
}

func txModifyN(tx *sql.Tx, rowsAffected int, query string, args ...any) error {
	var res sql.Result
	return modifyNWith(tx, rowsAffected, query, &res, args...)
}

func modifySingleWith(ctx iExec, query string, result *sql.Result, args ...any) error {
	n, res, err := modifyWith(ctx, query, args...)
	*result = res
	if err != nil {
		return err
	} else if n != 1 {
		return fmt.Errorf("count of affected rows is not one, but %d", n)
	} else {
		return nil
	}
}

func modifyWith(ctx iExec, query string, args ...any) (int64, sql.Result, error) {
	res, err := ctx.Exec(query, args...)
	if err != nil {
		return 0, nil, err
	}

	count, err := res.RowsAffected()
	if err != nil {
		return 0, nil, err
	}

	return count, res, nil
}

func modifyNWith(ctx iExec, rowsAffected int, query string, result *sql.Result, args ...any) error {
	res, err := ctx.Exec(query, args...)
	*result = res
	if err != nil {
		return err
	}

	count, err := res.RowsAffected()
	if err != nil {
		return err
	}

	// With ON DUPLICATE KEY UPDATE,
	// the affected-rows value per row is 1 if the row is inserted as a new row
	// and 2 if an existing row is updated.
	if count < int64(rowsAffected) || count > int64(2*rowsAffected) {
		return fmt.Errorf("unexpected rows affected: expected %d~%d result %d",
			rowsAffected, 2*rowsAffected, count)
	}

	return nil
}
